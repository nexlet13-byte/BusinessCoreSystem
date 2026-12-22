using System.Net;
using System.Text;
using BusinessCore.Application.Billing;
using BusinessCore.Application.Reports;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>入金明細一覧（絞り込み、並びと小計、赤伝・取消済、請求書番号、ページ、出力）の確認。同じ DB を使うので、テストごとに年を分ける。</summary>
public class ReceiptDetailListTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private async Task<int> CustomerAsync(string code, int? staffId = null)
    {
        var customer = new Customer { Code = code, Name = $"入金明細の会社{code}", ClosingDayValues = [10, 20], StaffEmployeeId = staffId };
        await DbAsync(async db =>
        {
            db.Add(customer);
            return await db.SaveChangesAsync();
        });
        return customer.Id;
    }

    /// <summary>入金を登録する。区分は区分マスタのコード（01=振込、02=現金、07=手数料）で指定する。</summary>
    private async Task<int> ReceiptAsync(int customerId, DateOnly date, decimal amount, string category = "01", string? note = null)
    {
        var categoryId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Receipt && c.Code == category).Select(c => c.Id).SingleAsync());
        int? bankAccountId = category == "01" ? await BankAccountIdAsync() : null;
        return await WithAsync(sp => sp.GetRequiredService<ReceiptService>().CreateAsync(new ReceiptInput
        {
            CustomerId = customerId,
            ReceiptDate = date,
            Lines = [new() { LineCategoryId = categoryId, Amount = amount, BankAccountId = bankAccountId, Note = note }],
        }));
    }

    private async Task ReverseReceiptAsync(int receiptId, DateOnly date)
    {
        var rowVersion = await DbAsync(db => db.Receipts.Where(r => r.Id == receiptId).Select(r => r.RowVersion).SingleAsync());
        await WithAsync(sp => sp.GetRequiredService<ReceiptService>().ReverseAsync(receiptId, date, Convert.ToBase64String(rowVersion)));
    }

    private Task<ReceiptDetailListModel> BuildAsync(
        DateOnly from, DateOnly to, string codeFrom, string codeTo, ReceiptDetailSort sort = ReceiptDetailSort.Date, string? staff = null,
        LineBehavior? behavior = null)
        => WithAsync(sp => sp.GetRequiredService<ReceiptDetailListService>().BuildAsync(
            new ReceiptDetailListQuery(from, to, sort, staff, codeFrom, codeTo, behavior)));

    private static IEnumerable<ReceiptDetailLine> Lines(ReceiptDetailListModel model) => model.Entries.Where(e => e.Line is not null).Select(e => e.Line!);

    [Fact]
    public async Task 期間と請求先の範囲で絞り込み期間の外は含めない()
    {
        var a = await CustomerAsync("T-RD01");
        var b = await CustomerAsync("T-RD02");
        var outside = await CustomerAsync("T-RD09");
        await ReceiptAsync(a, new(2080, 3, 5), 1_000);
        await ReceiptAsync(b, new(2080, 3, 6), 500);
        await ReceiptAsync(outside, new(2080, 3, 7), 9_000);
        await ReceiptAsync(a, new(2080, 4, 1), 7_000);
        await ReceiptAsync(a, new(2080, 2, 28), 8_000);

        var all = await BuildAsync(new(2080, 3, 1), new(2080, 3, 31), "T-RD01", "T-RD02");
        Assert.Equal([1_000m, 500m], Lines(all).Select(l => l.Amount));
        Assert.Equal(1_500m, all.Total.Amount);
        Assert.Equal(2, all.Total.Count);

        var one = await BuildAsync(new(2080, 3, 1), new(2080, 3, 31), "T-RD01", "T-RD01");
        Assert.Equal(1_000m, Assert.Single(Lines(one)).Amount);
        Assert.Contains("T-RD01", one.Conditions, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 担当者は得意先マスタの今の担当者で絞り込む()
    {
        var staff = new Employee { Code = "T-RDS", Name = "入金明細の担当" };
        await DbAsync(async db =>
        {
            db.Add(staff);
            return await db.SaveChangesAsync();
        });
        var mine = await CustomerAsync("T-RD11", staff.Id);
        var other = await CustomerAsync("T-RD12");
        await ReceiptAsync(mine, new(2081, 3, 5), 1_000);
        await ReceiptAsync(other, new(2081, 3, 6), 2_000);

        var model = await BuildAsync(new(2081, 3, 1), new(2081, 3, 31), "T-RD11", "T-RD12", staff: "T-RDS");

        Assert.Equal(1_000m, Assert.Single(Lines(model)).Amount);
        Assert.Contains("T-RDS", model.Conditions, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 区分で絞り込み区分別に小計する()
    {
        var customer = await CustomerAsync("T-RD21");
        await ReceiptAsync(customer, new(2082, 3, 5), 1_000, "01");
        await ReceiptAsync(customer, new(2082, 3, 6), 300, "02");
        await ReceiptAsync(customer, new(2082, 3, 7), 200, "01");

        var byBehavior = await BuildAsync(new(2082, 3, 1), new(2082, 3, 31), "T-RD21", "T-RD21", behavior: LineBehavior.BankTransfer);
        Assert.Equal([1_000m, 200m], Lines(byBehavior).Select(l => l.Amount));
        Assert.Contains("区分：振込", byBehavior.Conditions, StringComparison.Ordinal);

        var grouped = await BuildAsync(new(2082, 3, 1), new(2082, 3, 31), "T-RD21", "T-RD21", ReceiptDetailSort.Category);
        var subtotals = grouped.Entries.Where(e => e.IsSubtotal).ToList();
        Assert.Equal(["現金　小計", "振込　小計"], subtotals.Select(s => s.Label));
        Assert.Equal([300m, 1_200m], subtotals.Select(s => s.Totals!.Amount));
        Assert.Equal(1_500m, grouped.Total.Amount);

        await Assert.ThrowsAsync<DomainException>(() => BuildAsync(new(2082, 3, 1), new(2082, 3, 31), "T-RD21", "T-RD21", behavior: LineBehavior.Normal));
    }

    [Fact]
    public async Task 請求先別は請求先ごとに小計する()
    {
        var a = await CustomerAsync("T-RD31");
        var b = await CustomerAsync("T-RD32");
        await ReceiptAsync(b, new(2083, 3, 5), 500);
        await ReceiptAsync(a, new(2083, 3, 6), 100);
        await ReceiptAsync(a, new(2083, 3, 7), 200);

        var model = await BuildAsync(new(2083, 3, 1), new(2083, 3, 31), "T-RD31", "T-RD32", ReceiptDetailSort.Customer);

        var subtotals = model.Entries.Where(e => e.IsSubtotal).ToList();
        Assert.Equal([300m, 500m], subtotals.Select(s => s.Totals!.Amount));
        Assert.Equal([2, 1], subtotals.Select(s => s.Totals!.Count));
        Assert.StartsWith("T-RD31 ", subtotals[0].Label, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 取消の赤伝はマイナスで取り消された元の入金は取消済で出る()
    {
        var customer = await CustomerAsync("T-RD41");
        var original = await ReceiptAsync(customer, new(2084, 3, 5), 1_000, note: "誤入力");
        await ReverseReceiptAsync(original, new(2084, 3, 8));

        var model = await BuildAsync(new(2084, 3, 1), new(2084, 3, 31), "T-RD41", "T-RD41");

        var lines = Lines(model).ToList();
        Assert.Equal([1_000m, -1_000m], lines.Select(l => l.Amount));
        Assert.Contains("取消済", lines[0].Note, StringComparison.Ordinal);
        Assert.Contains("誤入力", lines[0].Note, StringComparison.Ordinal);
        Assert.Contains("赤伝", lines[1].Note, StringComparison.Ordinal);
        Assert.Equal(0m, model.Total.Amount);
    }

    [Fact]
    public async Task 振込は銀行口座を出し請求書に載せた入金は請求書番号を出す()
    {
        var customer = await CustomerAsync("T-RD51");
        var productId = await DbAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());
        var categoryId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == LineBehavior.Normal).Select(c => c.Id).FirstAsync());
        await WithAsync(sp => sp.GetRequiredService<DirectSaleService>().CreateDirectAsync(new DirectSaleInput
        {
            CustomerId = customer,
            SalesDate = new(2085, 3, 2),
            Lines = [new() { LineCategoryId = categoryId, ProductId = productId, Quantity = 1, UnitPrice = 1_000 }],
        }));
        await ReceiptAsync(customer, new(2085, 3, 5), 300);
        var invoiceId = (await WithAsync(sp => sp.GetRequiredService<ClosingService>().CloseAsync(new(2085, 3, 10), [customer])))[0];
        await ReceiptAsync(customer, new(2085, 3, 12), 400, "02");
        var number = await DbAsync(db => db.Invoices.Where(i => i.Id == invoiceId).Select(i => i.InvoiceNumber).SingleAsync());

        var lines = Lines(await BuildAsync(new(2085, 3, 1), new(2085, 3, 31), "T-RD51", "T-RD51")).ToList();

        Assert.Equal(number, lines[0].InvoiceNumber);
        Assert.False(string.IsNullOrEmpty(lines[0].BankAccount));
        Assert.Equal(string.Empty, lines[1].InvoiceNumber);
        Assert.Equal(string.Empty, lines[1].BankAccount);
    }

    [Fact]
    public async Task 開始が終了より後なら業務エラーにする()
    {
        var ex = await Assert.ThrowsAsync<DomainException>(() => BuildAsync(new(2086, 3, 31), new(2086, 3, 1), "T-RD01", "T-RD01"));

        Assert.Contains("入金日の開始", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 画面とCSVとPDFが出る()
    {
        var customer = await CustomerAsync("T-RD61");
        await ReceiptAsync(customer, new(2087, 3, 5), 1_234, note: "メモ");
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("sales@demo.local");
        const string Query = "from=2087-03-01&to=2087-03-31&customerCodeFrom=T-RD61&customerCodeTo=T-RD61&sort=Customer";

        var html = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri($"/ReceiptDetails?{Query}", UriKind.Relative)));
        Assert.Contains("入金明細の会社T-RD61", html, StringComparison.Ordinal);
        Assert.Contains("1,234", html, StringComparison.Ordinal);

        var csv = Encoding.UTF8.GetString(await client.GetByteArrayAsync(new Uri($"/ReceiptDetails/Csv?{Query}", UriKind.Relative)));
        var rows = csv.TrimStart('﻿').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, rows.Length);
        Assert.StartsWith("入金日,入金番号,", rows[0], StringComparison.Ordinal);
        Assert.StartsWith("2087/03/05,", rows[1], StringComparison.Ordinal);
        Assert.Contains(",T-RD61,入金明細の会社T-RD61,振込,1234,", rows[1], StringComparison.Ordinal);
        Assert.EndsWith(",メモ", rows[1], StringComparison.Ordinal);

        var pdf = await client.GetByteArrayAsync(new Uri($"/ReceiptDetails/Pdf?{Query}", UriKind.Relative));
        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));

        var invalid = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri("/ReceiptDetails?from=abc&to=2087-03-31", UriKind.Relative)));
        Assert.Contains("入金日の範囲を指定してください。", invalid, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/ReceiptDetails/Csv?from=abc&to=x", UriKind.Relative))).StatusCode);
    }

    [Fact]
    public async Task 画面は100行ずつページに分ける()
    {
        var customer = await CustomerAsync("T-RD71");
        for (var i = 0; i < 101; i++)
        {
            await ReceiptAsync(customer, new DateOnly(2088, 3, 1).AddDays(i % 28), 10 + i);
        }

        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("sales@demo.local");
        const string Query = "from=2088-03-01&to=2088-04-30&customerCodeFrom=T-RD71&customerCodeTo=T-RD71";

        var first = await client.GetStringAsync(new Uri($"/ReceiptDetails?{Query}", UriKind.Relative));
        var second = await client.GetStringAsync(new Uri($"/ReceiptDetails?{Query}&page=2", UriKind.Relative));

        Assert.Equal(100, System.Text.RegularExpressions.Regex.Count(first, "<a href=\"/Receipts/Details/"));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(second, "<a href=\"/Receipts/Details/"));
    }
}
