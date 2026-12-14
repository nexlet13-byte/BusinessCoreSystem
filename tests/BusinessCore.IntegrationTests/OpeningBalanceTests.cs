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

/// <summary>開始残高（前のシステムから引き継ぐ売掛金）の登録・締め・取消の確認。</summary>
public class OpeningBalanceTests(BusinessCoreWebFactory factory) : IClassFixture<BusinessCoreWebFactory>
{
    private static readonly DateOnly Closing = new(2026, 12, 20);
    private static readonly DateOnly Cutover = new(2026, 12, 31);
    private static readonly DateOnly FirstClosing = new(2027, 1, 20);

    private async Task<T> WithAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    private Task<T> DbAsync<T>(Func<BusinessCoreDbContext, Task<T>> query)
        => WithAsync(sp => query(sp.GetRequiredService<BusinessCoreDbContext>()));

    private async Task<int> CustomerAsync(string code)
    {
        var customer = new Customer { Code = code, Name = $"移行の会社{code}", ClosingDayValues = [20] };
        await DbAsync(async db =>
        {
            db.Add(customer);
            return await db.SaveChangesAsync();
        });
        return customer.Id;
    }

    private Task<int> RegisterAsync(int customerId, decimal billing, decimal received, decimal monthEnd)
        => WithAsync(sp => sp.GetRequiredService<OpeningBalanceService>().CreateAsync(new OpeningBalanceInput
        {
            CustomerId = customerId, ClosingDate = Closing, CutoverDate = Cutover,
            BillingBalance = billing, ReceivedAfterClosing = received, MonthEndBalance = monthEnd,
        }));

    /// <summary>1,000円（10%）の直接売上を登録する。</summary>
    private async Task<int> SaleAsync(int customerId, DateOnly date)
    {
        var productId = await DbAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());
        var categoryId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == LineBehavior.Normal).Select(c => c.Id).FirstAsync());
        return await WithAsync(sp => sp.GetRequiredService<SalesSlipService>().CreateDirectAsync(new DirectSaleInput
        {
            CustomerId = customerId,
            SalesDate = date,
            Lines = [new() { LineCategoryId = categoryId, ProductId = productId, Quantity = 1, UnitPrice = 1000 }],
        }));
    }

    private async Task<int> ReceiptAsync(int customerId, DateOnly date, decimal amount)
    {
        var categoryId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Receipt && c.Code == "01").Select(c => c.Id).SingleAsync());
        return await WithAsync(sp => sp.GetRequiredService<ReceiptService>().CreateAsync(new ReceiptInput
        {
            CustomerId = customerId, ReceiptDate = date, Lines = [new() { LineCategoryId = categoryId, Amount = amount }],
        }));
    }

    private Task<IReadOnlyList<int>> CloseAsync(DateOnly date, int customerId)
        => WithAsync(sp => sp.GetRequiredService<ClosingService>().CloseAsync(date, [customerId]));

    private Task<decimal> ReceivableAsync(int customerId)
        => DbAsync(db => (
            from entry in db.JournalEntries
            from line in entry.Lines
            join account in db.Accounts on line.AccountId equals account.Id
            where account.Code == SystemAccountCodes.AccountsReceivable && line.CustomerId == customerId
            select line.Debit - line.Credit).SumAsync());

    private Task<Invoice> InvoiceAsync(int id) => DbAsync(db => db.Invoices.AsNoTracking().Include(i => i.Taxes).SingleAsync(i => i.Id == id));

    private async Task CancelAsync(int openingId)
    {
        var rowVersion = await DbAsync(db => db.OpeningBalances.Where(o => o.Id == openingId).Select(o => o.RowVersion).SingleAsync());
        await WithAsync(async sp =>
        {
            await sp.GetRequiredService<OpeningBalanceService>().CancelAsync(openingId, Convert.ToBase64String(rowVersion));
            return 0;
        });
    }

    [Fact]
    public async Task 請求残高は前回請求額になり締日後の取引は最初の請求書に載る()
    {
        var customerId = await CustomerAsync("T-OB01");
        // 12/20 の請求残高 10,000円、21〜31日に入金 4,000円と売上 2,500円があり、月末残高は 8,500円。
        await RegisterAsync(customerId, 10_000, 4_000, 8_500);
        Assert.Equal(8_500m, await ReceivableAsync(customerId));

        var before = await WithAsync(sp => sp.GetRequiredService<CustomerBalanceService>().GetAsync(customerId));
        Assert.Equal(10_000m, before!.LastBilled);
        Assert.Equal(6_000m, before.UnpaidBilled);

        await SaleAsync(customerId, new DateOnly(2027, 1, 10));
        await ReceiptAsync(customerId, new DateOnly(2027, 1, 15), 1_000);
        var candidate = Assert.Single(await WithAsync(sp => sp.GetRequiredService<ClosingService>()
            .PreviewAsync(FirstClosing, "T-OB01", "T-OB01")));
        Assert.Null(candidate.Blocked);

        var invoice = await InvoiceAsync(Assert.Single(await CloseAsync(FirstClosing, customerId)));
        Assert.Equal(10_000m, invoice.PreviousAmount);
        Assert.Equal(5_000m, invoice.ReceiptAmount);
        Assert.Equal(3_500m, invoice.SalesAmount);
        Assert.Equal(100m, invoice.TaxAmount);
        Assert.Equal(2_500m, invoice.MigrationSales);
        Assert.Equal(4_000m, invoice.MigrationReceipts);
        Assert.Equal(new DateOnly(2026, 12, 21), invoice.PeriodFrom);
        // 移行前の分は、消費税の内訳に含めない。
        Assert.Equal(1_000m, Assert.Single(invoice.Taxes).AmountExcludingTax);
        // 今回請求額は、売掛金の残高と一致する。
        Assert.Equal(8_600m, invoice.BilledAmount);
        Assert.Equal(8_600m, await ReceivableAsync(customerId));

        var model = await WithAsync(sp => sp.GetRequiredService<InvoiceService>().BuildAsync(invoice.Id));
        Assert.Equal(2_500m, model.Migration!.Sales);
        Assert.Contains(model.Receipts, r => r.Amount == 4_000 && r.Description.StartsWith("移行前の入金", StringComparison.Ordinal));
        Assert.NotEmpty((await WithAsync(sp => sp.GetRequiredService<InvoiceService>().CreatePdfAsync(invoice.Id))).Content);

        // 次の締めには、開始残高をもう足さない。
        await SaleAsync(customerId, new DateOnly(2027, 2, 1));
        var next = await InvoiceAsync(Assert.Single(await CloseAsync(new DateOnly(2027, 2, 20), customerId)));
        Assert.Equal(8_600m, next.PreviousAmount);
        Assert.Equal(1_000m, next.SalesAmount);
        Assert.Equal(0m, next.MigrationSales);
    }

    [Fact]
    public async Task 取引がなくても締められ締め済みの開始残高は取り消せない()
    {
        var customerId = await CustomerAsync("T-OB02");
        var openingId = await RegisterAsync(customerId, 3_000, 0, 3_000);

        // 切替日以前の締日では締められない。
        await Assert.ThrowsAsync<DomainException>(() => CloseAsync(Cutover, customerId));

        var invoiceId = Assert.Single(await CloseAsync(FirstClosing, customerId));
        var invoice = await InvoiceAsync(invoiceId);
        Assert.Equal(3_000m, invoice.BilledAmount);
        Assert.Equal(0m, invoice.SalesAmount);

        await Assert.ThrowsAsync<DomainException>(() => CancelAsync(openingId));

        // 締めを取り消すと、開始残高も取り消せる。取り消すと赤仕訳で残高が戻る。
        var rowVersion = await DbAsync(db => db.Invoices.Where(i => i.Id == invoiceId).Select(i => i.RowVersion).SingleAsync());
        await WithAsync(async sp =>
        {
            await sp.GetRequiredService<ClosingService>().CancelAsync(invoiceId, Convert.ToBase64String(rowVersion));
            return 0;
        });
        await CancelAsync(openingId);
        Assert.Equal(0m, await ReceivableAsync(customerId));
        await Assert.ThrowsAsync<DomainException>(() => CancelAsync(openingId));

        // 取り消した後は、登録し直せる。
        await RegisterAsync(customerId, 3_500, 0, 3_500);
        Assert.Equal(3_500m, await ReceivableAsync(customerId));
    }

    [Fact]
    public async Task 切替日以前の取引は重ねて登録できない()
    {
        var customerId = await CustomerAsync("T-OB03");
        await RegisterAsync(customerId, 500, 0, 500);

        await Assert.ThrowsAsync<DomainException>(() => SaleAsync(customerId, Cutover));
        await Assert.ThrowsAsync<DomainException>(() => ReceiptAsync(customerId, Cutover, 500));
        await Assert.ThrowsAsync<DomainException>(() => RegisterAsync(customerId, 500, 0, 500));
        Assert.Equal(500m, await ReceivableAsync(customerId));

        await SaleAsync(customerId, Cutover.AddDays(1));
        await ReceiptAsync(customerId, Cutover.AddDays(1), 500);
    }

    [Fact]
    public async Task 登録できるのは切替日以前の取引がない請求先だけ()
    {
        // 切替日より後の取引が先にあっても、登録できる。
        var later = await CustomerAsync("T-OB04");
        await SaleAsync(later, new DateOnly(2027, 1, 5));
        await RegisterAsync(later, 700, 0, 700);

        var sold = await CustomerAsync("T-OB05");
        await SaleAsync(sold, new DateOnly(2026, 12, 25));
        await Assert.ThrowsAsync<DomainException>(() => RegisterAsync(sold, 700, 0, 700));

        var paid = await CustomerAsync("T-OB06");
        await ReceiptAsync(paid, new DateOnly(2026, 12, 25), 100);
        await Assert.ThrowsAsync<DomainException>(() => RegisterAsync(paid, 700, 0, 700));

        var billed = await CustomerAsync("T-OB07");
        await SaleAsync(billed, new DateOnly(2027, 1, 5));
        await CloseAsync(FirstClosing, billed);
        await Assert.ThrowsAsync<DomainException>(() => RegisterAsync(billed, 700, 0, 700));

        var child = new Customer { Code = "T-OB08", Name = "支店", ClosingDayValues = [20], BillingCustomerId = later };
        await DbAsync(async db =>
        {
            db.Add(child);
            return await db.SaveChangesAsync();
        });
        await Assert.ThrowsAsync<DomainException>(() => RegisterAsync(child.Id, 700, 0, 700));
    }

    [Fact]
    public async Task 画面から登録して取り消せ営業は照会だけできる()
    {
        var customerId = await CustomerAsync("T-OB09");
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("accounting@demo.local");

        var (_, token) = await client.GetFormAsync("/OpeningBalances/Create");
        var fields = new Dictionary<string, string>
        {
            ["CustomerId"] = $"{customerId}",
            ["ClosingDate"] = "2026-12-20",
            ["CutoverDate"] = "2026-12-30",
            ["BillingBalance"] = "12,000",
            ["MonthEndBalance"] = "15,000",
        };
        var invalid = await client.PostFormAsync("/OpeningBalances/Create", token, fields);
        Assert.Equal(HttpStatusCode.OK, invalid.StatusCode);
        Assert.Contains("月末の日付", WebUtility.HtmlDecode(await invalid.Content.ReadAsStringAsync()), StringComparison.Ordinal);

        fields["CutoverDate"] = "2026-12-31";
        var created = await client.PostFormAsync("/OpeningBalances/Create", token, fields);
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        var list = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri("/OpeningBalances", UriKind.Relative)));
        Assert.Contains("15,000", list, StringComparison.Ordinal);

        var opening = await DbAsync(db => db.OpeningBalances.AsNoTracking().SingleAsync(o => o.CustomerId == customerId));
        var sales = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await sales.DemoLoginAsync("sales@demo.local");
        Assert.Equal(HttpStatusCode.OK, (await sales.GetAsync(new Uri("/OpeningBalances", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await sales.GetAsync(new Uri("/OpeningBalances/Create", UriKind.Relative))).StatusCode);

        var (_, listToken) = await client.GetFormAsync("/OpeningBalances");
        var cancelled = await client.PostFormAsync($"/OpeningBalances/Cancel/{opening.Id}", listToken, new Dictionary<string, string>
        {
            ["rowVersion"] = Convert.ToBase64String(opening.RowVersion),
        });
        Assert.Equal(HttpStatusCode.Redirect, cancelled.StatusCode);
        Assert.Equal(0m, await ReceivableAsync(customerId));
    }
}
