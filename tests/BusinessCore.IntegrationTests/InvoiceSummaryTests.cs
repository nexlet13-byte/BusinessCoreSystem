using System.Net;
using System.Text;
using BusinessCore.Application.Billing;
using BusinessCore.Application.Reports;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>請求一覧表の集計と出力の確認。</summary>
public class InvoiceSummaryTests(BusinessCoreWebFactory factory) : IClassFixture<BusinessCoreWebFactory>
{
    private static readonly DateOnly From = new(2027, 1, 1);
    private static readonly DateOnly To = new(2027, 1, 31);

    private async Task<T> WithAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    private Task<T> DbAsync<T>(Func<BusinessCoreDbContext, Task<T>> query)
        => WithAsync(sp => query(sp.GetRequiredService<BusinessCoreDbContext>()));

    private async Task<int> CustomerAsync(string code, int? staffId = null)
    {
        var customer = new Customer { Code = code, Name = $"一覧の会社{code}", ClosingDayValues = [10, 20], StaffEmployeeId = staffId };
        await DbAsync(async db =>
        {
            db.Add(customer);
            return await db.SaveChangesAsync();
        });
        return customer.Id;
    }

    /// <summary>10%の直接売上を登録する。</summary>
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
            .Where(c => c.SlipKind == SlipKind.Receipt && c.Code == "01").Select(c => c.Id).SingleAsync());
        await WithAsync(sp => sp.GetRequiredService<ReceiptService>().CreateAsync(new ReceiptInput
        {
            CustomerId = customerId, ReceiptDate = date, Lines = [new() { LineCategoryId = categoryId, Amount = amount }],
        }));
    }

    private Task<int> CloseAsync(DateOnly date, int customerId)
        => WithAsync(async sp => (await sp.GetRequiredService<ClosingService>().CloseAsync(date, [customerId]))[0]);

    private Task<InvoiceSummaryModel> BuildAsync(InvoiceSummaryQuery query)
        => WithAsync(sp => sp.GetRequiredService<InvoiceSummaryService>().BuildAsync(query));

    private static InvoiceSummaryQuery Only(string code, bool excludeZero = false)
        => new(From, To, CustomerCodeFrom: code, CustomerCodeTo: code, ExcludeZero: excludeZero);

    [Fact]
    public async Task 同じ請求先が何枚あっても合計は二重に数えない()
    {
        var customerId = await CustomerAsync("T-IS01");
        await SaleAsync(customerId, new(2027, 1, 5), 1_000);
        await CloseAsync(new(2027, 1, 10), customerId);
        await ReceiptAsync(customerId, new(2027, 1, 15), 600);
        await SaleAsync(customerId, new(2027, 1, 16), 2_000);
        var second = await CloseAsync(new(2027, 1, 20), customerId);

        var model = await BuildAsync(Only("T-IS01"));

        var rows = Assert.Single(model.Groups).Rows;
        Assert.Equal(new DateOnly[] { new(2027, 1, 10), new(2027, 1, 20) }, rows.Select(r => r.ClosingDate));
        Assert.Equal([0m, 1_100m], rows.Select(r => r.Previous));
        Assert.Equal([1_100m, 2_700m], rows.Select(r => r.Billed));
        Assert.Equal(new InvoiceSummaryAmounts(0, 600, 3_000, 300, 2_700), model.Total);
        Assert.Equal(model.Total.Billed, model.Total.CarriedOver + model.Total.Sales + model.Total.Tax);

        // 範囲を後の締日だけにすると、前回請求額はその請求書の分になる。
        var later = await BuildAsync(Only("T-IS01") with { From = new(2027, 1, 20), To = new(2027, 1, 20) });
        Assert.Equal(new InvoiceSummaryAmounts(1_100, 600, 2_000, 200, 2_700), later.Total);

        // 取り消した請求書は出さない。
        var rowVersion = await DbAsync(db => db.Invoices.Where(i => i.Id == second).Select(i => i.RowVersion).SingleAsync());
        await WithAsync(async sp =>
        {
            await sp.GetRequiredService<ClosingService>().CancelAsync(second, Convert.ToBase64String(rowVersion));
            return 0;
        });
        Assert.Single(Assert.Single((await BuildAsync(Only("T-IS01"))).Groups).Rows);
    }

    [Fact]
    public async Task 今回請求額が0円以下の請求先は指定すると行をまとめて除く()
    {
        var paid = await CustomerAsync("T-IS02");
        await SaleAsync(paid, new(2027, 1, 5), 1_000);
        await CloseAsync(new(2027, 1, 10), paid);
        await ReceiptAsync(paid, new(2027, 1, 15), 1_100);
        await CloseAsync(new(2027, 1, 20), paid);

        Assert.Equal(2, Assert.Single((await BuildAsync(Only("T-IS02"))).Groups).Rows.Count);
        Assert.True((await BuildAsync(Only("T-IS02", excludeZero: true))).IsEmpty);
    }

    [Fact]
    public async Task 繰越を表示しないと期間分の売上だけを出し売上のない請求書は省く()
    {
        var customerId = await CustomerAsync("T-IS06");
        await SaleAsync(customerId, new(2027, 1, 5), 1_000);
        await CloseAsync(new(2027, 1, 10), customerId);
        await ReceiptAsync(customerId, new(2027, 1, 15), 1_100);
        await CloseAsync(new(2027, 1, 20), customerId);

        var model = await BuildAsync(Only("T-IS06") with { HideCarryOver = true, ExcludeZero = true });

        Assert.False(model.ShowsCarryOver);
        Assert.Equal(new DateOnly(2027, 1, 10), Assert.Single(Assert.Single(model.Groups).Rows).ClosingDate);
        Assert.Equal(1_100m, model.Total.SalesWithTax);

        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("sales@demo.local");
        const string Query = "from=2027-01-01&to=2027-01-31&customerCodeFrom=T-IS06&customerCodeTo=T-IS06&hideCarryOver=true&subtotals=true";
        var html = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri($"/InvoiceSummary?{Query}", UriKind.Relative)));
        Assert.Contains(">売上（税込）</th>", html, StringComparison.Ordinal);
        Assert.DoesNotContain(">前回請求額</th>", html, StringComparison.Ordinal);
        var csv = Encoding.UTF8.GetString(await client.GetByteArrayAsync(new Uri($"/InvoiceSummary/Csv?{Query}", UriKind.Relative)));
        var rows = csv.TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("締日,担当者コード,担当者名,請求先コード,請求先名,請求番号,売上（税抜）,消費税,売上（税込）,入金予定日,うち移行前の売上（税込）", rows[0]);
        Assert.Contains(",1000,100,1100,", Assert.Single(rows[1..]), StringComparison.Ordinal);
        var pdf = await client.GetByteArrayAsync(new Uri($"/InvoiceSummary/Pdf?{Query}", UriKind.Relative));
        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
    }

    [Fact]
    public async Task 担当者で絞り込み小計を出す()
    {
        var staff = new Employee { Code = "T-IE1", Name = "一覧 担当" };
        await DbAsync(async db =>
        {
            db.Add(staff);
            return await db.SaveChangesAsync();
        });
        var assigned = await CustomerAsync("T-IS03", staff.Id);
        var unassigned = await CustomerAsync("T-IS04");
        await SaleAsync(assigned, new(2027, 1, 5), 1_000);
        await SaleAsync(unassigned, new(2027, 1, 5), 2_000);
        await CloseAsync(new(2027, 1, 10), assigned);
        await CloseAsync(new(2027, 1, 10), unassigned);

        var filtered = await BuildAsync(new InvoiceSummaryQuery(From, To, StaffCode: "t-ie1"));
        Assert.Equal("T-IS03", Assert.Single(Assert.Single(filtered.Groups).Rows).CustomerCode);
        Assert.Equal("担当者：T-IE1 一覧 担当", filtered.Conditions);

        var all = await BuildAsync(new InvoiceSummaryQuery(From, To, Subtotals: true));
        Assert.Equal(1_100m, Assert.Single(all.Groups, g => g.Label == "T-IE1 一覧 担当").Subtotal.Billed);
        Assert.Equal("担当者なし", all.Groups[^1].Label);
        Assert.Equal(all.Total.Billed, all.Groups.Sum(g => g.Subtotal.Billed));

        await Assert.ThrowsAsync<DomainException>(() => BuildAsync(new InvoiceSummaryQuery(To, From)));
    }

    [Fact]
    public async Task 移行前の売上を含む請求書には印を付け画面とCSVとPDFを出力する()
    {
        var customerId = await CustomerAsync("T-IS05");
        await WithAsync(sp => sp.GetRequiredService<OpeningBalanceService>().CreateAsync(new OpeningBalanceInput
        {
            CustomerId = customerId, ClosingDate = new(2026, 12, 20), CutoverDate = new(2026, 12, 31),
            BillingBalance = 10_000, ReceivedAfterClosing = 4_000, MonthEndBalance = 8_500,
        }));
        await CloseAsync(new(2027, 1, 10), customerId);
        var number = await DbAsync(db => db.Invoices.Where(i => i.CustomerId == customerId).Select(i => i.InvoiceNumber).SingleAsync());
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("sales@demo.local");
        const string Query = "from=2027-01-01&to=2027-01-31&customerCodeFrom=T-IS05&customerCodeTo=T-IS05&subtotals=true";

        var html = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri($"/InvoiceSummary?{Query}", UriKind.Relative)));
        Assert.Contains("※2,500", html, StringComparison.Ordinal);
        Assert.Contains("※ 開始残高の移行前の売上（税込）を含みます。", html, StringComparison.Ordinal);
        Assert.Contains("担当者：担当者なし", html, StringComparison.Ordinal);

        var csv = Encoding.UTF8.GetString(await client.GetByteArrayAsync(new Uri($"/InvoiceSummary/Csv?{Query}", UriKind.Relative)));
        var rows = csv.TrimStart('﻿').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, rows.Length);
        Assert.StartsWith($"2027/01/10,,,T-IS05,一覧の会社T-IS05,{number},10000,4000,6000,2500,0,8500,", rows[1], StringComparison.Ordinal);
        Assert.EndsWith(",2500", rows[1], StringComparison.Ordinal);

        var pdf = await client.GetByteArrayAsync(new Uri($"/InvoiceSummary/Pdf?{Query}", UriKind.Relative));
        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));

        var invalid = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri("/InvoiceSummary?from=2027-01-01", UriKind.Relative)));
        Assert.Contains("締日の範囲を指定してください。", invalid, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/InvoiceSummary/Csv", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/InvoiceSummary/Pdf?from=abc&to=abc", UriKind.Relative))).StatusCode);
    }
}
