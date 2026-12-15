using System.Net;
using BusinessCore.Application.Billing;
using BusinessCore.Application.Common;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>貸倒引当金の設定（差額補充法）の、必要額・仕訳・取消の確認。</summary>
public partial class AllowanceProvisionTests(BusinessCoreWebFactory factory) : IClassFixture<BusinessCoreWebFactory>
{
    private async Task<T> WithAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    private Task<T> DbAsync<T>(Func<BusinessCoreDbContext, Task<T>> query)
        => WithAsync(sp => query(sp.GetRequiredService<BusinessCoreDbContext>()));

    private async Task<int> CustomerAsync(string code)
    {
        var customer = new Customer { Code = code, Name = $"引当金の会社{code}", ClosingDayValues = [20] };
        await DbAsync(async db =>
        {
            db.Add(customer);
            return await db.SaveChangesAsync();
        });
        return customer.Id;
    }

    /// <summary>10%の直接売上を登録する（売掛金は税込で、価格の1.1倍）。</summary>
    private async Task SaleAsync(int customerId, DateOnly date, decimal price)
    {
        var productId = await DbAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());
        var categoryId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == LineBehavior.Normal).Select(c => c.Id).FirstAsync());
        await WithAsync(sp => sp.GetRequiredService<SalesSlipService>().CreateDirectAsync(new DirectSaleInput
        {
            CustomerId = customerId,
            SalesDate = date,
            Lines = [new() { LineCategoryId = categoryId, ProductId = productId, Quantity = 1, UnitPrice = price }],
        }));
    }

    private async Task ReceiptAsync(int customerId, DateOnly date, decimal amount)
    {
        var categoryId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Receipt && c.Behavior == LineBehavior.BankTransfer).Select(c => c.Id).FirstAsync());
        await WithAsync(sp => sp.GetRequiredService<ReceiptService>().CreateAsync(new ReceiptInput
        {
            CustomerId = customerId,
            ReceiptDate = date,
            Lines = [new ReceiptLineInput { LineCategoryId = categoryId, Amount = amount }],
        }));
    }

    private static AllowanceProvisionInput Input(DateOnly asOf, decimal current, decimal one, decimal two, decimal three)
        => new() { AsOfDate = asOf, RateCurrent = current, RateOneMonth = one, RateTwoMonths = two, RateThreeMonthsOrMore = three };

    private Task<AllowancePreview> PreviewAsync(AllowanceProvisionInput input)
        => WithAsync(sp => sp.GetRequiredService<AllowanceProvisionService>().PreviewAsync(input));

    private Task<int> SetAsync(AllowanceProvisionInput input, decimal? expected = null)
        => WithAsync(sp => sp.GetRequiredService<AllowanceProvisionService>().CreateAsync(input, expected));

    private async Task CancelAsync(int id)
    {
        var rowVersion = await DbAsync(db => db.AllowanceProvisions.Where(p => p.Id == id).Select(p => p.RowVersion).SingleAsync());
        await WithAsync(async sp =>
        {
            await sp.GetRequiredService<AllowanceProvisionService>().CancelAsync(id, Convert.ToBase64String(rowVersion));
            return 0;
        });
    }

    /// <summary>月末までの、貸倒引当金（1290）の残高（貸方 − 借方）。</summary>
    private Task<decimal> AllowanceBalanceAsync(DateOnly asOf)
        => DbAsync(db => (
            from entry in db.JournalEntries
            where entry.EntryDate <= asOf
            from line in entry.Lines
            join account in db.Accounts on line.AccountId equals account.Id
            where account.Code == SystemAccountCodes.AllowanceForDoubtfulAccounts
            select line.Credit - line.Debit).SumAsync());

    private Task<AllowanceProvision> ProvisionAsync(int id)
        => DbAsync(db => db.AllowanceProvisions.Include(p => p.JournalEntry!).ThenInclude(j => j.Lines).SingleAsync(p => p.Id == id));

    private Task<string> CodeOfAsync(int accountId) => DbAsync(db => db.Accounts.Where(a => a.Id == accountId).Select(a => a.Code).SingleAsync());

    [Fact]
    public async Task 必要額の分だけ繰入の仕訳を作り取り消すと残高が戻る()
    {
        var customerId = await CustomerAsync("T-AL01");
        await SaleAsync(customerId, new(2040, 1, 10), 10_000);
        var asOf = new DateOnly(2040, 1, 31);

        // 売掛金は 11,000 円。当月の率 1% で 110 円が必要額になる。
        var id = await SetAsync(Input(asOf, 1, 0, 0, 0));
        try
        {
            var provision = await ProvisionAsync(id);
            Assert.Equal(110, provision.RequiredAmount);
            Assert.Equal(0, provision.BalanceBefore);
            Assert.Equal(110, provision.Adjustment);
            Assert.Equal(11_000, provision.Targets.Current);
            Assert.Equal(asOf, provision.JournalEntry!.EntryDate);

            var debit = provision.JournalEntry.Lines.Single(l => l.Debit == 110);
            var credit = provision.JournalEntry.Lines.Single(l => l.Credit == 110);
            Assert.Equal(SystemAccountCodes.ProvisionForDoubtfulAccounts, await CodeOfAsync(debit.AccountId));
            Assert.Equal(SystemAccountCodes.AllowanceForDoubtfulAccounts, await CodeOfAsync(credit.AccountId));
            Assert.Null(debit.CustomerId);
            Assert.Equal(110, await AllowanceBalanceAsync(asOf));
        }
        finally
        {
            await CancelAsync(id);
        }

        Assert.Equal(0, await AllowanceBalanceAsync(asOf));
        Assert.Equal(AllowanceProvisionStatus.Cancelled, (await ProvisionAsync(id)).Status);
    }

    [Fact]
    public async Task 差額補充で残高との差額だけを繰入し必要額が減れば戻入にする()
    {
        var customerId = await CustomerAsync("T-AL02");
        await SaleAsync(customerId, new(2041, 1, 10), 10_000);
        var january = await SetAsync(Input(new(2041, 1, 31), 1, 1, 0, 0));
        var created = new List<int> { january };
        try
        {
            // 2月：1月の売上は1か月前の区分になり 110、2月の売上 22,000 円の 1% が 220 で、必要額は 330。残高は 110 なので 220 を繰り入れる。
            await SaleAsync(customerId, new(2041, 2, 10), 20_000);
            var february = await SetAsync(Input(new(2041, 2, 28), 1, 1, 0, 0));
            created.Add(february);
            var feb = await ProvisionAsync(february);
            Assert.Equal((330, 110, 220), (feb.RequiredAmount, feb.BalanceBefore, feb.Adjustment));
            Assert.Equal(330, await AllowanceBalanceAsync(new(2041, 2, 28)));

            // 3月：率を0にすると必要額は0で、残高 330 を戻し入れる（借方 貸倒引当金、貸方 貸倒引当金戻入）。
            var march = await SetAsync(Input(new(2041, 3, 31), 0, 0, 0, 0));
            created.Add(march);
            var mar = await ProvisionAsync(march);
            Assert.Equal((0, 330, -330), (mar.RequiredAmount, mar.BalanceBefore, mar.Adjustment));
            var debit = mar.JournalEntry!.Lines.Single(l => l.Debit == 330);
            var credit = mar.JournalEntry.Lines.Single(l => l.Credit == 330);
            Assert.Equal(SystemAccountCodes.AllowanceForDoubtfulAccounts, await CodeOfAsync(debit.AccountId));
            Assert.Equal(SystemAccountCodes.AllowanceReversal, await CodeOfAsync(credit.AccountId));
            Assert.Equal(0, await AllowanceBalanceAsync(new(2041, 3, 31)));
        }
        finally
        {
            foreach (var id in Enumerable.Reverse(created))
            {
                await CancelAsync(id);
            }
        }

        Assert.Equal(0, await AllowanceBalanceAsync(new(2041, 12, 31)));
    }

    [Fact]
    public async Task 前受や過入金のマイナスの残高は対象にしない()
    {
        var asOf = new DateOnly(2042, 1, 31);
        var before = await PreviewAsync(Input(asOf, 1, 1, 1, 1));
        var customerId = await CustomerAsync("T-AL03");
        await ReceiptAsync(customerId, new(2042, 1, 10), 5_000);

        var after = await PreviewAsync(Input(asOf, 1, 1, 1, 1));
        Assert.Equal(before.Targets, after.Targets);
        Assert.Equal(before.Required, after.Required);
    }

    [Fact]
    public async Task 設定できない日付と率と順序はエラーにする()
    {
        // 月末でない日付、範囲外の率、小数第3位の率。
        await Assert.ThrowsAsync<DomainException>(() => PreviewAsync(Input(new(2043, 1, 30), 1, 1, 1, 1)));
        await Assert.ThrowsAsync<DomainException>(() => PreviewAsync(Input(new(2043, 1, 31), 100.01m, 0, 0, 0)));
        await Assert.ThrowsAsync<DomainException>(() => PreviewAsync(Input(new(2043, 1, 31), 0.125m, 0, 0, 0)));

        var customerId = await CustomerAsync("T-AL04");
        await SaleAsync(customerId, new(2043, 3, 10), 10_000);
        var id = await SetAsync(Input(new(2043, 3, 31), 1, 0, 0, 0));
        try
        {
            // 同じ月末の二重の設定と、最後の設定より前の月末への設定。
            await Assert.ThrowsAsync<DomainException>(() => SetAsync(Input(new(2043, 3, 31), 2, 0, 0, 0)));
            await Assert.ThrowsAsync<DomainException>(() => SetAsync(Input(new(2043, 2, 28), 2, 0, 0, 0)));

            // 残高が必要額と同じなら、設定は不要。
            var same = await Assert.ThrowsAsync<DomainException>(() => SetAsync(Input(new(2043, 4, 30), 0, 1, 0, 0)));
            Assert.Contains("設定は不要", same.Message, StringComparison.Ordinal);
        }
        finally
        {
            await CancelAsync(id);
        }
    }

    [Fact]
    public async Task 最後でない設定の取消と二重の取消はできない()
    {
        var customerId = await CustomerAsync("T-AL05");
        await SaleAsync(customerId, new(2044, 1, 10), 10_000);
        var first = await SetAsync(Input(new(2044, 1, 31), 1, 1, 1, 1));
        int? second = null;
        try
        {
            // 途中で失敗しても、設定が残って他のテストを巻き込まないように、取消は finally で行う。
            second = await SetAsync(Input(new(2044, 2, 29), 2, 2, 2, 2));
            var error = await Assert.ThrowsAsync<DomainException>(() => CancelAsync(first));
            Assert.Contains("後の設定から", error.Message, StringComparison.Ordinal);
        }
        finally
        {
            if (second is { } secondId)
            {
                await CancelAsync(secondId);
            }

            await CancelAsync(first);
        }

        await Assert.ThrowsAsync<DomainException>(() => CancelAsync(first));
    }

    [Fact]
    public async Task 取り消した月末にもう一度設定でき設定前の残高は元に戻っている()
    {
        var customerId = await CustomerAsync("T-AL08");
        await SaleAsync(customerId, new(2047, 1, 10), 10_000);
        var asOf = new DateOnly(2047, 1, 31);

        var first = await SetAsync(Input(asOf, 1, 0, 0, 0));
        await CancelAsync(first);

        // 元の仕訳と赤仕訳が打ち消し合うので、設定前の残高は0で、必要額の全額を繰り入れる。
        var second = await SetAsync(Input(asOf, 2, 0, 0, 0));
        try
        {
            var provision = await ProvisionAsync(second);
            Assert.Equal(0, provision.BalanceBefore);
            Assert.Equal(220, provision.Adjustment);
            Assert.Equal(220, await AllowanceBalanceAsync(asOf));
        }
        finally
        {
            await CancelAsync(second);
        }

        Assert.Equal(0, await AllowanceBalanceAsync(asOf));
    }

    [Fact]
    public async Task 古い行バージョンでの取消は競合にして設定を残す()
    {
        var customerId = await CustomerAsync("T-AL09");
        await SaleAsync(customerId, new(2048, 1, 10), 10_000);
        var id = await SetAsync(Input(new(2048, 1, 31), 1, 0, 0, 0));
        try
        {
            await Assert.ThrowsAsync<ConcurrencyException>(() => WithAsync(async sp =>
            {
                await sp.GetRequiredService<AllowanceProvisionService>().CancelAsync(id, Convert.ToBase64String(new byte[8]));
                return 0;
            }));
            Assert.Equal(AllowanceProvisionStatus.Active, (await ProvisionAsync(id)).Status);
        }
        finally
        {
            await CancelAsync(id);
        }
    }

    [Fact]
    public async Task 四か月以上前の売上も三か月以上前の区分に入る()
    {
        var customerId = await CustomerAsync("T-AL10");
        var asOf = new DateOnly(2050, 5, 31);
        // 他のテストの売上も年数が経って同じ区分に入るので、売上を足す前との差で確かめる。
        var before = await PreviewAsync(Input(asOf, 0, 0, 0, 10));
        await SaleAsync(customerId, new(2050, 1, 10), 10_000);

        var after = await PreviewAsync(Input(asOf, 0, 0, 0, 10));

        Assert.Equal(11_000, after.Targets.ThreeMonthsOrMore - before.Targets.ThreeMonthsOrMore);
        Assert.Equal(1_100, after.Required - before.Required);
    }

    [Fact]
    public async Task 計算せずに設定する送信は受け付けない()
    {
        var customerId = await CustomerAsync("T-AL11");
        await SaleAsync(customerId, new(2049, 1, 10), 10_000);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("admin@demo.local");
        var (_, token) = await client.GetFormAsync("/AllowanceProvisions/Create");

        // 確認用の差額（expectedAdjustment）が付いていない送信では、設定しない。
        var response = await client.PostFormAsync("/AllowanceProvisions/Create", token, new Dictionary<string, string>
        {
            ["AsOfDate"] = "2049-01-31", ["RateCurrent"] = "1", ["RateOneMonth"] = "0", ["RateTwoMonths"] = "0", ["RateThreeMonthsOrMore"] = "0",
            ["confirm"] = "true",
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(await DbAsync(db => db.AllowanceProvisions.AnyAsync(p => p.AsOfDate == new DateOnly(2049, 1, 31))));
    }

    [Fact]
    public async Task 画面に表示した差額と違う結果になるときは設定しない()
    {
        var customerId = await CustomerAsync("T-AL06");
        await SaleAsync(customerId, new(2045, 1, 10), 10_000);
        await Assert.ThrowsAsync<DomainException>(() => SetAsync(Input(new(2045, 1, 31), 1, 0, 0, 0), expected: 999));
        Assert.False(await DbAsync(db => db.AllowanceProvisions.AnyAsync(p => p.AsOfDate == new DateOnly(2045, 1, 31))));
    }

    [Fact]
    public async Task 画面で計算してから設定し一覧から取り消せる()
    {
        var customerId = await CustomerAsync("T-AL07");
        await SaleAsync(customerId, new(2046, 1, 10), 10_000);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("admin@demo.local");
        var (_, token) = await client.GetFormAsync("/AllowanceProvisions/Create");
        var fields = new Dictionary<string, string>
        {
            ["AsOfDate"] = "2046-01-31", ["RateCurrent"] = "1", ["RateOneMonth"] = "0", ["RateTwoMonths"] = "0", ["RateThreeMonthsOrMore"] = "0",
        };

        // 「計算する」では仕訳を作らず、結果を表示する。
        var preview = await client.PostFormAsync("/AllowanceProvisions/Create", token, fields);
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        var html = await preview.Content.ReadAsStringAsync();
        Assert.Contains("allowancePreview", html, StringComparison.Ordinal);
        Assert.Contains("繰入額", html, StringComparison.Ordinal);
        Assert.False(await DbAsync(db => db.AllowanceProvisions.AnyAsync(p => p.AsOfDate == new DateOnly(2046, 1, 31))));

        // 「設定する」で設定し、一覧に戻る。
        fields["confirm"] = "true";
        fields["expectedAdjustment"] = "110";
        var created = await client.PostFormAsync("/AllowanceProvisions/Create", token, fields);
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        var list = await client.GetStringAsync(new Uri("/AllowanceProvisions", UriKind.Relative));
        Assert.Contains("2046/01/31", list, StringComparison.Ordinal);

        var id = await DbAsync(db => db.AllowanceProvisions.Where(p => p.AsOfDate == new DateOnly(2046, 1, 31)).Select(p => p.Id).SingleAsync());
        var rowVersion = await DbAsync(db => db.AllowanceProvisions.Where(p => p.Id == id).Select(p => p.RowVersion).SingleAsync());
        var cancelled = await client.PostFormAsync($"/AllowanceProvisions/Cancel/{id}", token, new Dictionary<string, string>
        {
            ["rowVersion"] = Convert.ToBase64String(rowVersion),
        });
        Assert.Equal(HttpStatusCode.Redirect, cancelled.StatusCode);
        Assert.Equal(AllowanceProvisionStatus.Cancelled, (await ProvisionAsync(id)).Status);
    }
}
