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

/// <summary>得意先元帳の行と残高、出力の確認。</summary>
public class CustomerLedgerTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private static readonly DateOnly From = new(2027, 1, 1);
    private static readonly DateOnly To = new(2027, 1, 31);

    private async Task<int> CustomerAsync(string code, int? billingId = null)
    {
        var customer = new Customer { Code = code, Name = $"元帳の会社{code}", ClosingDayValues = [20], BillingCustomerId = billingId };
        await DbAsync(async db =>
        {
            db.Add(customer);
            return await db.SaveChangesAsync();
        });
        return customer.Id;
    }

    /// <summary>10%の直接売上を登録する。</summary>
    private async Task SaleAsync(int customerId, DateOnly date, decimal price, decimal quantity = 1)
    {
        var productId = await DbAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());
        var categoryId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == LineBehavior.Normal).Select(c => c.Id).FirstAsync());
        await WithAsync(sp => sp.GetRequiredService<DirectSaleService>().CreateDirectAsync(new DirectSaleInput
        {
            CustomerId = customerId,
            SalesDate = date,
            Lines = [new() { LineCategoryId = categoryId, ProductId = productId, Quantity = quantity, UnitPrice = price }],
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

    private Task<IReadOnlyList<int>> CloseAsync(DateOnly date, int customerId)
        => WithAsync(sp => sp.GetRequiredService<ClosingService>().CloseAsync(date, [customerId]));

    private Task<CustomerLedgerModel> BuildAsync(CustomerLedgerQuery query)
        => WithAsync(sp => sp.GetRequiredService<CustomerLedgerService>().BuildAsync(query));

    private static CustomerLedgerQuery Only(string code, bool byBilling = true)
        => new(From, To, byBilling, CustomerCodeFrom: code, CustomerCodeTo: code);

    private Task<decimal> BalanceListAsync(string code, DateOnly month)
        => WithAsync(async sp => (await sp.GetRequiredService<ReceivableBalanceService>()
            .BuildAsync(new ReceivableBalanceQuery(month, CustomerCodeFrom: code, CustomerCodeTo: code))).Total.Balance);

    [Fact]
    public async Task 元帳は得意先マスタの担当者で絞り込める()
    {
        var staff = new Employee { Code = "T-CLS", Name = "元帳の担当" };
        await DbAsync(async db =>
        {
            db.Add(staff);
            return await db.SaveChangesAsync();
        });
        var mine = new Customer { Code = "T-CLS1", Name = "元帳の担当の会社", ClosingDayValues = [20], StaffEmployeeId = staff.Id };
        await DbAsync(async db =>
        {
            db.Add(mine);
            return await db.SaveChangesAsync();
        });
        var other = await CustomerAsync("T-CLS2");
        await SaleAsync(mine.Id, new(2027, 1, 10), 1_000);
        await SaleAsync(other, new(2027, 1, 11), 2_000);

        var model = await BuildAsync(new CustomerLedgerQuery(From, To, StaffCode: "T-CLS"));

        var sheet = Assert.Single(model.Sheets);
        Assert.Equal("T-CLS1", sheet.CustomerCode);
        Assert.Equal("T-CLS", sheet.StaffCode);
    }

    [Fact]
    public async Task 繰越と売上と消費税と入金と締めを並べ残高は残高一覧表と一致する()
    {
        var customerId = await CustomerAsync("T-CL01");
        await SaleAsync(customerId, new(2026, 12, 25), 500);
        // 伝票ごとの消費税は0円×2。請求の締めでまとめて計算すると1円になる。
        await SaleAsync(customerId, new(2027, 1, 5), 5);
        await SaleAsync(customerId, new(2027, 1, 6), 5);
        await SaleAsync(customerId, new(2027, 1, 7), 1_000, 2);
        await ReceiptAsync(customerId, new(2027, 1, 10), 550);
        await CloseAsync(new(2027, 1, 20), customerId);
        var cancelled = await ReceiptAsync(customerId, new(2027, 1, 25), 100);
        var rowVersion = await DbAsync(db => db.Receipts.Where(r => r.Id == cancelled).Select(r => r.RowVersion).SingleAsync());
        await WithAsync(sp => sp.GetRequiredService<ReceiptService>()
            .ReverseAsync(cancelled, new(2027, 1, 26), Convert.ToBase64String(rowVersion)));

        var sheet = Assert.Single((await BuildAsync(Only("T-CL01"))).Sheets);

        Assert.Equal(
            [
                CustomerLedgerRowKind.Carried, CustomerLedgerRowKind.Sales, CustomerLedgerRowKind.Sales,
                CustomerLedgerRowKind.Sales, CustomerLedgerRowKind.Sales, CustomerLedgerRowKind.Receipt,
                CustomerLedgerRowKind.TaxAdjustment, CustomerLedgerRowKind.Closing,
                CustomerLedgerRowKind.Receipt, CustomerLedgerRowKind.Receipt,
            ],
            sheet.Rows.Select(r => r.Kind));
        Assert.Equal([550m, 555m, 560m, 2_560m, 2_760m, 2_210m, 2_211m, null, 2_111m, 2_211m], sheet.Rows.Select(r => r.Balance));
        var goods = sheet.Rows[3];
        Assert.Equal((2m, 1_000m, 2_000m), (goods.Quantity, goods.UnitPrice, goods.Sales));
        Assert.Equal((2_010m, 201m, 550m, 2_211m), (sheet.SalesTotal, sheet.TaxTotal, sheet.ReceiptTotal, sheet.EndBalance));
        Assert.Contains("請求額", sheet.Rows[7].Description, StringComparison.Ordinal);
        Assert.Equal("入金：振込の取消", sheet.Rows[^1].Description);
        Assert.Equal(await BalanceListAsync("T-CL01", From), sheet.EndBalance);
    }

    [Fact]
    public async Task 請求先ごとは支店の売上も並べ得意先ごとは支店の売上だけを出す()
    {
        var head = await CustomerAsync("T-CL02");
        var branch = await CustomerAsync("T-CL03", head);
        await SaleAsync(head, new(2027, 1, 5), 1_000);
        await SaleAsync(branch, new(2027, 1, 6), 2_000);

        var billing = Assert.Single((await BuildAsync(Only("T-CL02"))).Sheets);
        Assert.Equal(3_300m, billing.EndBalance);
        Assert.Contains(billing.Rows, r => r.Description.EndsWith("（得意先：元帳の会社T-CL03）", StringComparison.Ordinal));
        Assert.Empty((await BuildAsync(Only("T-CL03"))).Sheets);

        var model = await BuildAsync(Only("T-CL03", byBilling: false));
        var sheet = Assert.Single(model.Sheets);
        Assert.Null(sheet.EndBalance);
        Assert.Equal((2_000m, 200m), (sheet.SalesTotal, sheet.TaxTotal));
        Assert.All(sheet.Rows, r => Assert.Null(r.Balance));
    }

    [Fact]
    public async Task 開始残高は切替日の行になり前の期間には出ず後の期間では繰越になる()
    {
        var customerId = await CustomerAsync("T-CL04");
        await WithAsync(sp => sp.GetRequiredService<OpeningBalanceService>().CreateAsync(new OpeningBalanceInput
        {
            CustomerId = customerId, ClosingDate = new(2026, 12, 20), CutoverDate = new(2026, 12, 31),
            BillingBalance = 10_000, ReceivedAfterClosing = 4_000, MonthEndBalance = 8_500,
        }));

        var december = Assert.Single((await BuildAsync(Only("T-CL04") with { From = new(2026, 12, 1), To = new(2026, 12, 31) })).Sheets);
        Assert.Equal([0m, 8_500m], december.Rows.Select(r => r.Balance));
        Assert.Equal("開始残高", december.Rows[1].Description);
        var january = Assert.Single((await BuildAsync(Only("T-CL04"))).Sheets);
        Assert.Equal(8_500m, Assert.Single(january.Rows).Balance);
        Assert.Empty((await BuildAsync(Only("T-CL04") with { From = new(2026, 11, 1), To = new(2026, 11, 30) })).Sheets);
    }

    [Fact]
    public async Task 画面用の元帳は全社分の元帳と同じ内容で表示する1社の明細だけを持つ()
    {
        var first = await CustomerAsync("T-CL07");
        var second = await CustomerAsync("T-CL08");
        var third = await CustomerAsync("T-CL09");
        await SaleAsync(first, new(2026, 12, 20), 500);
        await SaleAsync(first, new(2027, 1, 5), 1_000);
        await ReceiptAsync(first, new(2027, 1, 10), 300);
        await CloseAsync(new(2027, 1, 20), first);
        await SaleAsync(second, new(2027, 1, 6), 2_000);
        // 期間内に動きがなく、前期繰越もない会社（third）は、一覧に出ない。
        Assert.True(third > 0);
        var query = new CustomerLedgerQuery(From, To, true, CustomerCodeFrom: "T-CL07", CustomerCodeTo: "T-CL09");

        var full = await BuildAsync(query);
        var screen = await WithAsync(sp => sp.GetRequiredService<CustomerLedgerService>().BuildScreenAsync(query, "T-CL08"));

        Assert.Equal(full.Sheets.Select(s => s.CustomerCode), screen.Choices.Select(c => c.Code));
        Assert.Equal(["T-CL07", "T-CL08"], screen.Choices.Select(c => c.Code));
        Assert.Equal(full.Sheets.Single(s => s.CustomerCode == "T-CL08").Rows, screen.Sheet!.Rows);
        Assert.Equal(full.Sheets.Single(s => s.CustomerCode == "T-CL08").EndBalance, screen.Sheet.EndBalance);

        // 指定がないか、対象にないコードなら、先頭の会社。先頭の会社も、繰越・入金・締めを含めて同じになる。
        var firstShown = await WithAsync(sp => sp.GetRequiredService<CustomerLedgerService>().BuildScreenAsync(query, "NONE"));
        Assert.Equal("T-CL07", firstShown.Sheet!.CustomerCode);
        Assert.Equal(full.Sheets[0].Rows, firstShown.Sheet.Rows);

        // 得意先ごとは、売上の明細だけ。
        var byCustomer = await WithAsync(sp => sp.GetRequiredService<CustomerLedgerService>()
            .BuildScreenAsync(query with { ByBillingCustomer = false }, null));
        Assert.False(byCustomer.ByBillingCustomer);
        Assert.Equal(["T-CL07", "T-CL08"], byCustomer.Choices.Select(c => c.Code));
        Assert.DoesNotContain(byCustomer.Sheet!.Rows, r => r.Kind != CustomerLedgerRowKind.Sales);

        // 対象がない条件では、会社の一覧も明細も空。
        var none = await WithAsync(sp => sp.GetRequiredService<CustomerLedgerService>().BuildScreenAsync(
            new CustomerLedgerQuery(new(2000, 1, 1), new(2000, 1, 31), true, CustomerCodeFrom: "T-CL07", CustomerCodeTo: "T-CL09"), null));
        Assert.Empty(none.Choices);
        Assert.Null(none.Sheet);
    }

    [Fact]
    public async Task 画面は1社ずつ表示しCSVとPDFは全社を出力する()
    {
        var first = await CustomerAsync("T-CL05");
        var second = await CustomerAsync("T-CL06");
        await SaleAsync(first, new(2027, 1, 5), 1_000);
        await SaleAsync(second, new(2027, 1, 5), 2_000);
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("sales@demo.local");
        const string Query = "from=2027-01-01&to=2027-01-31&customerCodeFrom=T-CL05&customerCodeTo=T-CL06";

        var html = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri($"/CustomerLedgers?{Query}", UriKind.Relative)));
        Assert.Contains("対象 2 社", html, StringComparison.Ordinal);
        Assert.Contains("1,100", html, StringComparison.Ordinal);
        Assert.DoesNotContain("2,200", html, StringComparison.Ordinal);
        // 先頭の会社では「前の会社」は押せず、「次の会社」で2社目に送れる。
        Assert.DoesNotContain("id=\"previousCustomer\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"nextCustomer\"", html, StringComparison.Ordinal);
        Assert.Contains("1 / 2 社", html, StringComparison.Ordinal);
        var shown = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri($"/CustomerLedgers?{Query}&show=T-CL06", UriKind.Relative)));
        Assert.Contains("2,200", shown, StringComparison.Ordinal);
        Assert.Contains("id=\"previousCustomer\"", shown, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"nextCustomer\"", shown, StringComparison.Ordinal);
        var branch = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri($"/CustomerLedgers?{Query}&unit=customer", UriKind.Relative)));
        Assert.DoesNotContain(">残高</th>", branch, StringComparison.Ordinal);

        var csv = Encoding.UTF8.GetString(await client.GetByteArrayAsync(new Uri($"/CustomerLedgers/Csv?{Query}", UriKind.Relative)));
        var rows = csv.TrimStart('﻿').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        // 見出し＋2社×（繰越・明細・消費税）。
        Assert.Equal(7, rows.Length);
        Assert.EndsWith(",1,箱,1000,1000,,1000", rows[2], StringComparison.Ordinal);

        var pdf = await client.GetByteArrayAsync(new Uri($"/CustomerLedgers/Pdf?{Query}", UriKind.Relative));
        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
        var empty = await client.GetByteArrayAsync(new Uri("/CustomerLedgers/Pdf?from=2000-01-01&to=2000-01-31", UriKind.Relative));
        Assert.Equal("%PDF", Encoding.ASCII.GetString(empty, 0, 4));

        var invalid = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri("/CustomerLedgers?from=2027-02-01&to=2027-01-01", UriKind.Relative)));
        Assert.Contains("期間の開始は、終了以前の日付にしてください。", invalid, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/CustomerLedgers/Csv", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/CustomerLedgers/Pdf?from=abc&to=abc", UriKind.Relative))).StatusCode);
    }
}
