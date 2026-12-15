using System.Net;
using System.Text;
using BusinessCore.Application.Billing;
using BusinessCore.Application.Reports;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>売掛金年齢表の、発生月への割り当てと出力の確認。</summary>
public class ReceivableAgingTests(BusinessCoreWebFactory factory) : IClassFixture<BusinessCoreWebFactory>
{
    private async Task<T> WithAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    private Task<T> DbAsync<T>(Func<BusinessCoreDbContext, Task<T>> query)
        => WithAsync(sp => query(sp.GetRequiredService<BusinessCoreDbContext>()));

    private async Task<int> CustomerAsync(string code, int? staffId = null)
    {
        var customer = new Customer { Code = code, Name = $"年齢表の会社{code}", ClosingDayValues = [20], StaffEmployeeId = staffId };
        await DbAsync(async db =>
        {
            db.Add(customer);
            return await db.SaveChangesAsync();
        });
        return customer.Id;
    }

    /// <summary>10%の直接売上を登録する（返品は金額がマイナスになる）。伝票の Id を返す。</summary>
    private async Task<int> SaleAsync(int customerId, DateOnly date, decimal price, bool isReturn = false)
    {
        var productId = await DbAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());
        var behavior = isReturn ? LineBehavior.Return : LineBehavior.Normal;
        var categoryId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == behavior).Select(c => c.Id).FirstAsync());
        return await WithAsync(sp => sp.GetRequiredService<SalesSlipService>().CreateDirectAsync(new DirectSaleInput
        {
            CustomerId = customerId,
            SalesDate = date,
            Lines = [new() { LineCategoryId = categoryId, ProductId = productId, Quantity = 1, UnitPrice = price }],
        }));
    }

    private async Task<int> ReceiptAsync(int customerId, DateOnly date, decimal amount)
    {
        var categoryId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Receipt && c.Behavior == LineBehavior.BankTransfer).Select(c => c.Id).FirstAsync());
        return await WithAsync(sp => sp.GetRequiredService<ReceiptService>().CreateAsync(new ReceiptInput
        {
            CustomerId = customerId,
            ReceiptDate = date,
            Lines = [new ReceiptLineInput { LineCategoryId = categoryId, Amount = amount }],
        }));
    }

    private async Task<AgingBuckets> AgingAsync(string code, int year, int month)
    {
        var model = await WithAsync(sp => sp.GetRequiredService<ReceivableAgingService>()
            .BuildAsync(new ReceivableAgingQuery(new(year, month, 1), CustomerCodeFrom: code, CustomerCodeTo: code)));
        return model.Total;
    }

    [Fact]
    public async Task 月をまたぐ売上と一部入金は古い分から充当して発生月に分ける()
    {
        var customerId = await CustomerAsync("T-RA01");
        await SaleAsync(customerId, new(2027, 1, 10), 1_000);
        await SaleAsync(customerId, new(2027, 2, 10), 2_000);
        await SaleAsync(customerId, new(2027, 3, 10), 3_000);
        await ReceiptAsync(customerId, new(2027, 3, 20), 1_500);

        // 2月末：入金前なので、発生した月のとおり。
        Assert.Equal(new AgingBuckets(Current: 2_200, OneMonth: 1_100), await AgingAsync("T-RA01", 2027, 2));
        // 3月末：1月分は全額、2月分は400が充当される。
        Assert.Equal(new AgingBuckets(Current: 3_300, OneMonth: 1_800), await AgingAsync("T-RA01", 2027, 3));
        // 時間がたつと、同じ残高が古い列へ動く。
        Assert.Equal(new AgingBuckets(OneMonth: 3_300, TwoMonths: 1_800), await AgingAsync("T-RA01", 2027, 4));
        Assert.Equal(new AgingBuckets(ThreeMonthsOrMore: 5_100), await AgingAsync("T-RA01", 2027, 6));
        // 売上より前の月は、残高がないので行に出ない。
        Assert.True((await AgingAsync("T-RA01", 2026, 12)).IsEmpty);
    }

    [Fact]
    public async Task 合計は売掛金残高一覧表の月末残高と一致する()
    {
        var customerId = await CustomerAsync("T-RA02");
        await SaleAsync(customerId, new(2027, 1, 5), 4_000);
        await SaleAsync(customerId, new(2027, 2, 5), 1_000);
        await ReceiptAsync(customerId, new(2027, 2, 25), 2_500);

        foreach (var month in new[] { 1, 2, 3 })
        {
            var balance = await WithAsync(sp => sp.GetRequiredService<ReceivableBalanceService>().BuildAsync(
                new ReceivableBalanceQuery(new(2027, month, 1), CustomerCodeFrom: "T-RA02", CustomerCodeTo: "T-RA02")));
            Assert.Equal(balance.Total.Balance, (await AgingAsync("T-RA02", 2027, month)).Total);
        }
    }

    [Fact]
    public async Task 全額が入金済みなら出ず多く入金した分は当月の列にマイナスで出る()
    {
        var paid = await CustomerAsync("T-RA03");
        await SaleAsync(paid, new(2027, 1, 5), 1_000);
        await ReceiptAsync(paid, new(2027, 1, 25), 1_100);
        var model = await ModelAsync("T-RA03", new(2027, 1, 1));
        Assert.True(model.IsEmpty);

        var over = await CustomerAsync("T-RA04");
        await SaleAsync(over, new(2027, 1, 5), 1_000);
        await ReceiptAsync(over, new(2027, 2, 25), 1_500);
        Assert.Equal(new AgingBuckets(Current: -400), await AgingAsync("T-RA04", 2027, 2));
    }

    private Task<ReceivableAgingModel> ModelAsync(string code, DateOnly month)
        => WithAsync(sp => sp.GetRequiredService<ReceivableAgingService>()
            .BuildAsync(new ReceivableAgingQuery(month, CustomerCodeFrom: code, CustomerCodeTo: code)));

    [Fact]
    public async Task 取り消した入金は充当されなかったものとして扱う()
    {
        var customerId = await CustomerAsync("T-RA05");
        await SaleAsync(customerId, new(2027, 1, 5), 1_000);
        await SaleAsync(customerId, new(2027, 2, 5), 2_000);
        var receiptId = await ReceiptAsync(customerId, new(2027, 2, 20), 1_100);
        var rowVersion = await DbAsync(db => db.Receipts.Where(r => r.Id == receiptId).Select(r => r.RowVersion).SingleAsync());
        Assert.Equal(new AgingBuckets(Current: 2_200), await AgingAsync("T-RA05", 2027, 2));

        await WithAsync(sp => sp.GetRequiredService<ReceiptService>()
            .ReverseAsync(receiptId, new(2027, 2, 21), Convert.ToBase64String(rowVersion)));

        Assert.Equal(new AgingBuckets(Current: 2_200, OneMonth: 1_100), await AgingAsync("T-RA05", 2027, 2));
    }

    [Fact]
    public async Task 開始残高は切替日の月に発生したものとして扱い取り消すと出ない()
    {
        var customerId = await CustomerAsync("T-RA06");
        var id = await WithAsync(sp => sp.GetRequiredService<OpeningBalanceService>().CreateAsync(new OpeningBalanceInput
        {
            CustomerId = customerId, ClosingDate = new(2026, 12, 20), CutoverDate = new(2026, 12, 31),
            BillingBalance = 10_000, ReceivedAfterClosing = 4_000, MonthEndBalance = 8_500,
        }));

        Assert.Equal(new AgingBuckets(Current: 8_500), await AgingAsync("T-RA06", 2026, 12));
        Assert.Equal(new AgingBuckets(TwoMonths: 8_500), await AgingAsync("T-RA06", 2027, 2));

        var rowVersion = await DbAsync(db => db.OpeningBalances.Where(o => o.Id == id).Select(o => o.RowVersion).SingleAsync());
        await WithAsync(async sp =>
        {
            await sp.GetRequiredService<OpeningBalanceService>().CancelAsync(id, Convert.ToBase64String(rowVersion));
            return 0;
        });
        Assert.True((await ModelAsync("T-RA06", new(2027, 2, 1))).IsEmpty);
    }

    [Fact]
    public async Task 返品は古い売掛金から充当して当月の列をマイナスにしない()
    {
        var customerId = await CustomerAsync("T-RA10");
        await SaleAsync(customerId, new(2027, 1, 10), 1_000);
        await SaleAsync(customerId, new(2027, 3, 5), 300, isReturn: true);

        // 3月末：1月の売上1,100から、返品330が充当される。
        Assert.Equal(new AgingBuckets(TwoMonths: 770), await AgingAsync("T-RA10", 2027, 3));
    }

    [Fact]
    public async Task 古い月の売上を取り消すと元の月から引かれ取消した月の売上は残る()
    {
        var customerId = await CustomerAsync("T-RA11");
        var january = await SaleAsync(customerId, new(2027, 1, 10), 1_000);
        await SaleAsync(customerId, new(2027, 3, 5), 500);
        var rowVersion = await DbAsync(db => db.SalesSlips.Where(s => s.Id == january).Select(s => s.RowVersion).SingleAsync());
        await WithAsync(sp => sp.GetRequiredService<SalesSlipService>()
            .ReverseAsync(january, new(2027, 3, 6), Convert.ToBase64String(rowVersion)));

        // 1月の売上は赤伝で消え、3月の売上550だけが残る（当月）。
        Assert.Equal(new AgingBuckets(Current: 550), await AgingAsync("T-RA11", 2027, 3));
        // 2月末の時点では、まだ1月の売上が残っている。
        Assert.Equal(new AgingBuckets(OneMonth: 1_100), await AgingAsync("T-RA11", 2027, 2));
    }

    [Fact]
    public async Task 取り消した開始残高は同じ日付の赤仕訳で打ち消し合い後の売上に影響しない()
    {
        var customerId = await CustomerAsync("T-RA12");
        var id = await WithAsync(sp => sp.GetRequiredService<OpeningBalanceService>().CreateAsync(new OpeningBalanceInput
        {
            CustomerId = customerId, ClosingDate = new(2026, 12, 31), CutoverDate = new(2026, 12, 31),
            BillingBalance = 5_000, MonthEndBalance = 5_000,
        }));
        await SaleAsync(customerId, new(2027, 1, 20), 1_000);
        var rowVersion = await DbAsync(db => db.OpeningBalances.Where(o => o.Id == id).Select(o => o.RowVersion).SingleAsync());
        await WithAsync(async sp =>
        {
            await sp.GetRequiredService<OpeningBalanceService>().CancelAsync(id, Convert.ToBase64String(rowVersion));
            return 0;
        });

        // 取消は開始残高と同じ日付の赤仕訳なので打ち消し合い、1月の売上だけが残る。
        Assert.Equal(new AgingBuckets(Current: 1_100), await AgingAsync("T-RA12", 2027, 1));
    }

    [Fact]
    public async Task 後の月に取り消した入金は充当されなかったものとして扱う()
    {
        var customerId = await CustomerAsync("T-RA13");
        await SaleAsync(customerId, new(2027, 1, 5), 1_000);
        await SaleAsync(customerId, new(2027, 2, 5), 2_000);
        var receiptId = await ReceiptAsync(customerId, new(2027, 2, 20), 1_100);
        var rowVersion = await DbAsync(db => db.Receipts.Where(r => r.Id == receiptId).Select(r => r.RowVersion).SingleAsync());
        await WithAsync(sp => sp.GetRequiredService<ReceiptService>()
            .ReverseAsync(receiptId, new(2027, 4, 5), Convert.ToBase64String(rowVersion)));

        Assert.Equal(new AgingBuckets(Current: 0, OneMonth: 0, TwoMonths: 2_200, ThreeMonthsOrMore: 1_100), await AgingAsync("T-RA13", 2027, 4));
    }

    [Fact]
    public async Task 担当者で絞り込み小計を出す()
    {
        var staff = new Employee { Code = "T-RAS", Name = "年齢 担当" };
        await DbAsync(async db =>
        {
            db.Add(staff);
            return await db.SaveChangesAsync();
        });
        var assigned = await CustomerAsync("T-RA07", staff.Id);
        var unassigned = await CustomerAsync("T-RA08");
        await SaleAsync(assigned, new(2027, 1, 8), 1_000);
        await SaleAsync(unassigned, new(2027, 1, 9), 2_000);

        var filtered = await WithAsync(sp => sp.GetRequiredService<ReceivableAgingService>()
            .BuildAsync(new ReceivableAgingQuery(new(2027, 1, 1), StaffCode: "t-ras")));
        Assert.Equal("T-RA07", Assert.Single(Assert.Single(filtered.Groups).Rows).CustomerCode);
        Assert.Equal("担当者：T-RAS 年齢 担当", filtered.Conditions);

        var all = await WithAsync(sp => sp.GetRequiredService<ReceivableAgingService>()
            .BuildAsync(new ReceivableAgingQuery(new(2027, 1, 1), Subtotals: true)));
        var group = Assert.Single(all.Groups, g => g.Label == "T-RAS 年齢 担当");
        Assert.Equal(1_100m, group.Subtotal.Current);
        Assert.Contains(all.Groups[^1].Rows, r => r.CustomerCode == "T-RA08");

        await Assert.ThrowsAsync<DomainException>(() => WithAsync(sp => sp.GetRequiredService<ReceivableAgingService>()
            .BuildAsync(new ReceivableAgingQuery(new(2027, 1, 1), StaffCode: "NONE"))));
    }

    [Fact]
    public async Task 画面とCSVとPDFを出力する()
    {
        var customerId = await CustomerAsync("T-RA09");
        await SaleAsync(customerId, new(2027, 1, 8), 1_000);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("sales@demo.local");
        const string Query = "month=2027-02&customerCodeFrom=T-RA09&customerCodeTo=T-RA09&subtotals=true";

        var html = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri($"/ReceivableAging?{Query}", UriKind.Relative)));
        Assert.Contains("年齢表の会社T-RA09", html, StringComparison.Ordinal);
        Assert.Contains("1,100", html, StringComparison.Ordinal);
        Assert.Contains("担当者：担当者なし", html, StringComparison.Ordinal);

        var csv = Encoding.UTF8.GetString(await client.GetByteArrayAsync(new Uri($"/ReceivableAging/Csv?{Query}", UriKind.Relative)));
        var rows = csv.TrimStart('﻿').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, rows.Length);
        // 1月の売上は、2月末では1か月前の列になる。
        Assert.Equal("2027/02,,,T-RA09,年齢表の会社T-RA09,0,1100,0,0,1100", rows[1]);

        var pdf = await client.GetByteArrayAsync(new Uri($"/ReceivableAging/Pdf?{Query}", UriKind.Relative));
        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));

        var invalid = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri("/ReceivableAging?month=abc", UriKind.Relative)));
        Assert.Contains("対象の年月を指定してください。", invalid, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/ReceivableAging/Csv?month=abc", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/ReceivableAging/Pdf", UriKind.Relative))).StatusCode);
    }
}
