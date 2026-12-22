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

/// <summary>入金残一覧（請求先ごとのいちばん新しい請求書の入金残）の確認。同じ DB を使うので、テストごとに年を分ける。</summary>
public class ReceiptBalanceListTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private async Task<int> CustomerAsync(string code, int? staffId = null)
    {
        var customer = new Customer { Code = code, Name = $"入金残の会社{code}", ClosingDayValues = [10, 20], StaffEmployeeId = staffId };
        await DbAsync(async db =>
        {
            db.Add(customer);
            return await db.SaveChangesAsync();
        });
        return customer.Id;
    }

    /// <summary>10%の直接売上を登録する（税込は価格の1.1倍）。</summary>
    private async Task SaleAsync(int customerId, DateOnly date, decimal price)
    {
        var productId = await DbAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());
        var categoryId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == LineBehavior.Normal).Select(c => c.Id).FirstAsync());
        await WithAsync(sp => sp.GetRequiredService<DirectSaleService>().CreateDirectAsync(new DirectSaleInput
        {
            CustomerId = customerId,
            SalesDate = date,
            Lines = [new() { LineCategoryId = categoryId, ProductId = productId, Quantity = 1, UnitPrice = price }],
        }));
    }

    private async Task<int> ReceiptAsync(int customerId, DateOnly date, decimal amount)
    {
        var categoryId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Receipt && c.Code == "01").Select(c => c.Id).SingleAsync());
        var bankAccountId = await BankAccountIdAsync();
        return await WithAsync(sp => sp.GetRequiredService<ReceiptService>().CreateAsync(new ReceiptInput
        {
            CustomerId = customerId, ReceiptDate = date, Lines = [new() { LineCategoryId = categoryId, Amount = amount, BankAccountId = bankAccountId }],
        }));
    }

    private async Task ReverseReceiptAsync(int receiptId, DateOnly date)
    {
        var rowVersion = await DbAsync(db => db.Receipts.Where(r => r.Id == receiptId).Select(r => r.RowVersion).SingleAsync());
        await WithAsync(sp => sp.GetRequiredService<ReceiptService>().ReverseAsync(receiptId, date, Convert.ToBase64String(rowVersion)));
    }

    private Task<int> CloseAsync(DateOnly date, int customerId)
        => WithAsync(async sp => (await sp.GetRequiredService<ClosingService>().CloseAsync(date, [customerId]))[0]);

    private Task<ReceiptBalanceListModel> BuildAsync(string code, DateOnly asOf, bool outstandingOnly = true, bool overdueOnly = false)
        => WithAsync(sp => sp.GetRequiredService<ReceiptBalanceListService>().BuildAsync(
            new ReceiptBalanceQuery(asOf, CustomerCodeFrom: code, CustomerCodeTo: code, OutstandingOnly: outstandingOnly, OverdueOnly: overdueOnly)));

    [Fact]
    public async Task 請求後の入金を引いた入金残と期日超過日数を出す()
    {
        var customer = await CustomerAsync("T-RB01");
        await SaleAsync(customer, new(2060, 1, 5), 1_000);
        await CloseAsync(new(2060, 1, 10), customer);
        await ReceiptAsync(customer, new(2060, 1, 15), 400);

        var first = Assert.Single((await BuildAsync("T-RB01", new(2060, 1, 31))).Rows);
        Assert.Equal(1_100m, first.Billed);
        Assert.Equal(400m, first.Received);
        Assert.Equal(700m, first.Remaining);
        Assert.Equal(new DateOnly(2060, 1, 10), first.ClosingDate);

        // 期日の前は超過なし。期日の5日後は5日超過。
        Assert.Equal(0, (await BuildAsync("T-RB01", first.DueDate)).Rows.Single().OverdueDays);
        Assert.Equal(5, (await BuildAsync("T-RB01", first.DueDate.AddDays(5))).Rows.Single().OverdueDays);
        Assert.Empty((await BuildAsync("T-RB01", first.DueDate, overdueOnly: true)).Rows);
        Assert.Single((await BuildAsync("T-RB01", first.DueDate.AddDays(1), overdueOnly: true)).Rows);
    }

    [Fact]
    public async Task 全額入金済みは既定では出ず条件を外すと残0で出る()
    {
        var customer = await CustomerAsync("T-RB02");
        await SaleAsync(customer, new(2061, 1, 5), 1_000);
        await CloseAsync(new(2061, 1, 10), customer);
        await ReceiptAsync(customer, new(2061, 1, 20), 1_100);

        Assert.Empty((await BuildAsync("T-RB02", new(2061, 1, 31))).Rows);
        var row = Assert.Single((await BuildAsync("T-RB02", new(2061, 1, 31), outstandingOnly: false)).Rows);
        Assert.Equal(0m, row.Remaining);
        Assert.Equal(0, row.OverdueDays);
    }

    [Fact]
    public async Task 次の請求書を締めると古い請求書は出ず新しい請求書に繰り越した額が出る()
    {
        var customer = await CustomerAsync("T-RB03");
        await SaleAsync(customer, new(2062, 1, 5), 1_000);
        var first = await CloseAsync(new(2062, 1, 10), customer);
        await SaleAsync(customer, new(2062, 1, 12), 500);
        await ReceiptAsync(customer, new(2062, 1, 15), 400);
        var second = await CloseAsync(new(2062, 1, 20), customer);

        var row = Assert.Single((await BuildAsync("T-RB03", new(2062, 1, 31))).Rows);
        var numbers = await DbAsync(db => db.Invoices.Where(i => i.Id == first || i.Id == second).ToDictionaryAsync(i => i.Id, i => i.InvoiceNumber));
        Assert.Equal(numbers[second], row.InvoiceNumber);
        // 1,100 − 入金400 ＋ 売上550 ＝ 1,250。2枚目の請求書に載った入金は、請求後の入金に数えない。
        Assert.Equal(1_250m, row.Billed);
        Assert.Equal(0m, row.Received);

        // 基準日を2枚目の締日の前にすると、1枚目が出る（その日までの入金は、まだ1月15日より前なので0）。
        var past = Assert.Single((await BuildAsync("T-RB03", new(2062, 1, 12))).Rows);
        Assert.Equal(numbers[first], past.InvoiceNumber);
        Assert.Equal(1_100m, past.Remaining);
    }

    [Fact]
    public async Task 取り消した入金は引かれず基準日より後の入金も数えない()
    {
        var customer = await CustomerAsync("T-RB04");
        await SaleAsync(customer, new(2063, 1, 5), 1_000);
        await CloseAsync(new(2063, 1, 10), customer);
        var cancelled = await ReceiptAsync(customer, new(2063, 1, 15), 300);
        await ReverseReceiptAsync(cancelled, new(2063, 1, 16));
        await ReceiptAsync(customer, new(2063, 2, 15), 200);

        var january = Assert.Single((await BuildAsync("T-RB04", new(2063, 1, 31))).Rows);
        Assert.Equal(0m, january.Received);
        Assert.Equal(1_100m, january.Remaining);
        var february = Assert.Single((await BuildAsync("T-RB04", new(2063, 2, 28))).Rows);
        Assert.Equal(200m, february.Received);
    }

    [Fact]
    public async Task 請求書を取り消すと一つ前の請求書が出る()
    {
        var customer = await CustomerAsync("T-RB05");
        await SaleAsync(customer, new(2064, 1, 5), 1_000);
        var first = await CloseAsync(new(2064, 1, 10), customer);
        await SaleAsync(customer, new(2064, 1, 12), 500);
        var second = await CloseAsync(new(2064, 1, 20), customer);
        var rowVersion = await DbAsync(db => db.Invoices.Where(i => i.Id == second).Select(i => i.RowVersion).SingleAsync());
        await WithAsync(async sp =>
        {
            await sp.GetRequiredService<ClosingService>().CancelAsync(second, Convert.ToBase64String(rowVersion));
            return 0;
        });

        var row = Assert.Single((await BuildAsync("T-RB05", new(2064, 1, 31))).Rows);
        var firstNumber = await DbAsync(db => db.Invoices.Where(i => i.Id == first).Select(i => i.InvoiceNumber).SingleAsync());
        Assert.Equal(firstNumber, row.InvoiceNumber);
    }

    [Fact]
    public async Task 担当者と請求先の範囲で絞り担当者ごとの小計を付け並びを変えられる()
    {
        var staffId = await DbAsync(db => db.Employees.Where(e => e.UserName == "sales@demo.local").Select(e => e.Id).SingleAsync());
        var assigned = await CustomerAsync("T-RB06", staffId);
        var other = await CustomerAsync("T-RB07");
        foreach (var (customer, amount) in new[] { (assigned, 1_000m), (other, 2_000m) })
        {
            await SaleAsync(customer, new(2065, 1, 5), amount);
            await CloseAsync(new(2065, 1, 10), customer);
        }

        var model = await WithAsync(sp => sp.GetRequiredService<ReceiptBalanceListService>().BuildAsync(
            new ReceiptBalanceQuery(new(2065, 3, 31), CustomerCodeFrom: "T-RB06", CustomerCodeTo: "T-RB07", Subtotals: true)));
        Assert.True(model.HasSubtotals);
        Assert.Equal(2, model.Groups.Count);
        Assert.Equal(3_300m, model.Total.Remaining);
        Assert.Equal(1_100m, model.Groups[0].Subtotal.Remaining);

        var staffOnly = await WithAsync(sp => sp.GetRequiredService<ReceiptBalanceListService>().BuildAsync(
            new ReceiptBalanceQuery(new(2065, 3, 31), StaffCode: "E002", CustomerCodeFrom: "T-RB06", CustomerCodeTo: "T-RB07")));
        Assert.All(staffOnly.Rows, r => Assert.Equal("T-RB06", r.CustomerCode));

        var byOverdue = await WithAsync(sp => sp.GetRequiredService<ReceiptBalanceListService>().BuildAsync(
            new ReceiptBalanceQuery(new(2065, 3, 31), CustomerCodeFrom: "T-RB06", CustomerCodeTo: "T-RB07", Sort: ReceiptBalanceSort.Overdue)));
        Assert.Equal(2, byOverdue.Rows.Count());

        await Assert.ThrowsAsync<DomainException>(() => WithAsync(sp => sp.GetRequiredService<ReceiptBalanceListService>().BuildAsync(
            new ReceiptBalanceQuery(new(2065, 3, 31), StaffCode: "NONE"))));
        await Assert.ThrowsAsync<DomainException>(() => WithAsync(sp => sp.GetRequiredService<ReceiptBalanceListService>().BuildAsync(
            new ReceiptBalanceQuery(new(2065, 3, 31), Sort: (ReceiptBalanceSort)99))));
    }

    [Fact]
    public async Task 画面とCSVとPDFが出る()
    {
        var customer = await CustomerAsync("T-RB08");
        await SaleAsync(customer, new(2066, 1, 5), 1_000);
        await CloseAsync(new(2066, 1, 10), customer);
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("sales@demo.local");
        const string Query = "asOf=2066-01-31&customerCodeFrom=T-RB08&customerCodeTo=T-RB08&subtotals=true&outstandingOnly=true";

        var html = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri($"/ReceiptBalanceList?{Query}", UriKind.Relative)));
        Assert.Contains("入金残の会社T-RB08", html, StringComparison.Ordinal);
        Assert.Contains("1,100", html, StringComparison.Ordinal);

        var csv = Encoding.UTF8.GetString(await client.GetByteArrayAsync(new Uri($"/ReceiptBalanceList/Csv?{Query}", UriKind.Relative)));
        var rows = csv.TrimStart('﻿').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, rows.Length);
        Assert.StartsWith("基準日,", rows[0], StringComparison.Ordinal);
        Assert.StartsWith("2066/01/31,,,T-RB08,入金残の会社T-RB08,", rows[1], StringComparison.Ordinal);
        Assert.EndsWith(",1100,0,1100,0", rows[1], StringComparison.Ordinal);

        var pdf = await client.GetByteArrayAsync(new Uri($"/ReceiptBalanceList/Pdf?{Query}", UriKind.Relative));
        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));

        var invalid = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri("/ReceiptBalanceList?asOf=abc", UriKind.Relative)));
        Assert.Contains("基準日を指定してください。", invalid, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/ReceiptBalanceList/Csv?asOf=abc", UriKind.Relative))).StatusCode);
    }
}
