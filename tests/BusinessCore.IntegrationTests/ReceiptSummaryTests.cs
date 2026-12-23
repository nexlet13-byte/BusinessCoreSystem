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

/// <summary>入金集計（軸、赤伝、前年同期との比較、売掛金残高一覧表との一致、出力）の確認。同じ DB を使うので、テストごとに年を分ける。</summary>
public class ReceiptSummaryTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private async Task<int> CustomerAsync(string code, int? staffId = null)
    {
        var customer = new Customer { Code = code, Name = $"入金集計の会社{code}", ClosingDayValues = [10, 20], StaffEmployeeId = staffId };
        await DbAsync(async db =>
        {
            db.Add(customer);
            return await db.SaveChangesAsync();
        });
        return customer.Id;
    }

    /// <summary>入金を登録する。区分は区分マスタのコード（01=振込、02=現金、07=手数料、08=値引き）で指定する。</summary>
    private async Task<int> ReceiptAsync(int customerId, DateOnly date, decimal amount, string category = "01")
    {
        var categoryId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Receipt && c.Code == category).Select(c => c.Id).SingleAsync());
        int? bankAccountId = category == "01" ? await BankAccountIdAsync() : null;
        return await WithAsync(sp => sp.GetRequiredService<ReceiptService>().CreateAsync(new ReceiptInput
        {
            CustomerId = customerId,
            ReceiptDate = date,
            Lines = [new() { LineCategoryId = categoryId, Amount = amount, BankAccountId = bankAccountId }],
        }));
    }

    /// <summary>1枚に振込と手数料の2明細がある入金を登録する。</summary>
    private async Task TwoLineReceiptAsync(int customerId, DateOnly date, decimal transfer, decimal fee)
    {
        var categories = await DbAsync(db => db.LineCategories.Where(c => c.SlipKind == SlipKind.Receipt).ToDictionaryAsync(c => c.Code, c => c.Id));
        var bankAccountId = await BankAccountIdAsync();
        await WithAsync(sp => sp.GetRequiredService<ReceiptService>().CreateAsync(new ReceiptInput
        {
            CustomerId = customerId,
            ReceiptDate = date,
            Lines =
            [
                new() { LineCategoryId = categories["01"], Amount = transfer, BankAccountId = bankAccountId },
                new() { LineCategoryId = categories["07"], Amount = fee },
            ],
        }));
    }

    private async Task ReverseReceiptAsync(int receiptId, DateOnly date)
    {
        var rowVersion = await DbAsync(db => db.Receipts.Where(r => r.Id == receiptId).Select(r => r.RowVersion).SingleAsync());
        await WithAsync(sp => sp.GetRequiredService<ReceiptService>().ReverseAsync(receiptId, date, Convert.ToBase64String(rowVersion)));
    }

    private Task<ReceiptSummaryModel> BuildAsync(
        DateOnly from, DateOnly to, string code, ReceiptSummaryAxis first, ReceiptSummaryAxis? second = null, bool compare = false, string? staff = null)
        => WithAsync(sp => sp.GetRequiredService<ReceiptSummaryService>().BuildAsync(
            new ReceiptSummaryQuery(from, to, first, second, staff, code, code, compare)));

    [Fact]
    public async Task 月別と日別に件数と入金額を集計する()
    {
        var customer = await CustomerAsync("T-RS01");
        await ReceiptAsync(customer, new(2094, 3, 5), 1_000);
        await ReceiptAsync(customer, new(2094, 3, 5), 200, "02");
        await ReceiptAsync(customer, new(2094, 4, 1), 500);
        await ReceiptAsync(customer, new(2094, 5, 1), 9_000);

        var byMonth = await BuildAsync(new(2094, 3, 1), new(2094, 4, 30), "T-RS01", ReceiptSummaryAxis.Month);
        Assert.Equal(["2094/03", "2094/04"], byMonth.Groups.Select(g => g.Label));
        Assert.Equal([1_200m, 500m], byMonth.Groups.Select(g => g.Amounts.Amount));
        Assert.Equal([2, 1], byMonth.Groups.Select(g => g.Amounts.Count));
        Assert.Equal(new ReceiptSummaryAmounts(3, 1_700m), byMonth.Total);
        Assert.Equal("入金月別", byMonth.Title);

        var byDay = await BuildAsync(new(2094, 3, 1), new(2094, 4, 30), "T-RS01", ReceiptSummaryAxis.Day);
        Assert.Equal(["2094/03/05", "2094/04/01"], byDay.Groups.Select(g => g.Label));
    }

    [Fact]
    public async Task 区分と銀行口座の軸は区分マスタの順で口座のない明細は口座なしにまとめる()
    {
        var customer = await CustomerAsync("T-RS02");
        await TwoLineReceiptAsync(customer, new(2095, 3, 5), 1_000, 50);
        await ReceiptAsync(customer, new(2095, 3, 6), 300, "02");

        var byCategory = await BuildAsync(new(2095, 3, 1), new(2095, 3, 31), "T-RS02", ReceiptSummaryAxis.Category);
        Assert.Equal(["振込", "現金", "手数料"], byCategory.Groups.Select(g => g.Label));
        Assert.Equal([1_000m, 300m, 50m], byCategory.Groups.Select(g => g.Amounts.Amount));
        // 1枚の入金に2明細あっても、枚数は区分ごとに1枚ずつ。合計は2枚の入金なので2枚。
        Assert.Equal([1, 1, 1], byCategory.Groups.Select(g => g.Amounts.Count));
        Assert.Equal(2, byCategory.Total.Count);

        var byAccount = await BuildAsync(new(2095, 3, 1), new(2095, 3, 31), "T-RS02", ReceiptSummaryAxis.BankAccount);
        Assert.Equal("口座なし", byAccount.Groups[^1].Label);
        Assert.Equal(350m, byAccount.Groups[^1].Amounts.Amount);
        Assert.Equal(1_000m, byAccount.Groups[0].Amounts.Amount);
    }

    [Fact]
    public async Task 二段の軸は一段目ごとに小計を持つ()
    {
        var customer = await CustomerAsync("T-RS03");
        await ReceiptAsync(customer, new(2096, 3, 5), 1_000);
        await ReceiptAsync(customer, new(2096, 3, 6), 300, "02");
        await ReceiptAsync(customer, new(2096, 4, 6), 200, "02");

        var model = await BuildAsync(new(2096, 3, 1), new(2096, 4, 30), "T-RS03", ReceiptSummaryAxis.Month, ReceiptSummaryAxis.Category);

        Assert.Equal("入金月別・区分別", model.Title);
        Assert.Equal([1_300m, 200m], model.Groups.Select(g => g.Amounts.Amount));
        Assert.Equal(["振込", "現金"], model.Groups[0].Rows.Select(r => r.Label));
        Assert.Equal([1_000m, 300m], model.Groups[0].Rows.Select(r => r.Amounts.Amount));
        Assert.Equal(1_500m, model.Total.Amount);
    }

    [Fact]
    public async Task 取消の赤伝は金額も枚数も引いて取り消した入金は0になる()
    {
        var customer = await CustomerAsync("T-RS04");
        var original = await ReceiptAsync(customer, new(2097, 3, 5), 1_000);
        await ReceiptAsync(customer, new(2097, 3, 6), 400);
        await ReverseReceiptAsync(original, new(2097, 3, 8));

        var model = await BuildAsync(new(2097, 3, 1), new(2097, 3, 31), "T-RS04", ReceiptSummaryAxis.Month);
        Assert.Equal(new ReceiptSummaryAmounts(1, 400m), model.Total);

        // 取消が期間の外なら、元の入金だけが残る。
        var before = await BuildAsync(new(2097, 3, 1), new(2097, 3, 7), "T-RS04", ReceiptSummaryAxis.Month);
        Assert.Equal(new ReceiptSummaryAmounts(2, 1_400m), before.Total);
        var reversalOnly = await BuildAsync(new(2097, 3, 8), new(2097, 3, 31), "T-RS04", ReceiptSummaryAxis.Month);
        Assert.Equal(new ReceiptSummaryAmounts(-1, -1_000m), reversalOnly.Total);
    }

    [Fact]
    public async Task 請求先と担当者の軸は担当者なしを最後にまとめて担当者で絞り込める()
    {
        var staff = new Employee { Code = "T-RSS", Name = "入金集計の担当" };
        await DbAsync(async db =>
        {
            db.Add(staff);
            return await db.SaveChangesAsync();
        });
        var mine = await CustomerAsync("T-RS11", staff.Id);
        var other = await CustomerAsync("T-RS12");
        await ReceiptAsync(mine, new(2098, 3, 5), 1_000);
        await ReceiptAsync(other, new(2098, 3, 6), 2_000);

        var byStaff = await WithAsync(sp => sp.GetRequiredService<ReceiptSummaryService>().BuildAsync(
            new ReceiptSummaryQuery(new(2098, 3, 1), new(2098, 3, 31), ReceiptSummaryAxis.Staff, null, null, "T-RS11", "T-RS12")));
        Assert.Equal(["T-RSS 入金集計の担当", "担当者なし"], byStaff.Groups.Select(g => g.Label));
        Assert.Equal([1_000m, 2_000m], byStaff.Groups.Select(g => g.Amounts.Amount));

        var filtered = await BuildAsync(new(2098, 3, 1), new(2098, 3, 31), "T-RS11", ReceiptSummaryAxis.Customer, staff: "T-RSS");
        Assert.Equal(["T-RS11 入金集計の会社T-RS11"], filtered.Groups.Select(g => g.Label));
        Assert.Contains("T-RSS", filtered.Conditions, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 前年同期と比べると増減と前年比が出て前年にだけある行も出る()
    {
        var customer = await CustomerAsync("T-RS05");
        await ReceiptAsync(customer, new(2099, 3, 5), 1_500);
        await ReceiptAsync(customer, new(2098, 3, 5), 1_000);
        await ReceiptAsync(customer, new(2098, 3, 6), 700, "02");

        var model = await BuildAsync(new(2099, 3, 1), new(2099, 3, 31), "T-RS05", ReceiptSummaryAxis.Category, compare: true);

        Assert.True(model.Compare);
        Assert.Equal(new ReportPeriod(new(2098, 3, 1), new(2098, 3, 31)), model.PreviousPeriod);
        var transfer = Assert.Single(model.Groups, g => g.Label == "振込");
        Assert.Equal(1_000m, transfer.PreviousAmount);
        Assert.Equal(500m, transfer.Difference);
        Assert.Equal(1.5m, transfer.Ratio);
        // 前年にだけある区分（現金）は、今の入金額が0で出る。
        var cash = Assert.Single(model.Groups, g => g.Label == "現金");
        Assert.Equal(0m, cash.Amounts.Amount);
        Assert.Equal(700m, cash.PreviousAmount);
        Assert.Equal(1_700m, model.PreviousAmount);
        Assert.Equal(-200m, model.Difference);
    }

    [Fact]
    public async Task 売掛金残高一覧表の入金の列と同じ期間では合計が一致する()
    {
        var customer = await CustomerAsync("T-RS06");
        var original = await ReceiptAsync(customer, new(2093, 3, 2), 900);
        await ReceiptAsync(customer, new(2093, 3, 3), 1_000);
        await ReceiptAsync(customer, new(2093, 3, 4), 300, "02");
        await ReceiptAsync(customer, new(2093, 3, 5), 120, "07");
        await ReceiptAsync(customer, new(2093, 3, 6), 80, "08");
        await TwoLineReceiptAsync(customer, new(2093, 3, 7), 500, 40);
        await ReverseReceiptAsync(original, new(2093, 3, 9));
        // 月の外の入金は、どちらにも入らない。
        await ReceiptAsync(customer, new(2093, 4, 1), 7_000);

        var summary = await BuildAsync(new(2093, 3, 1), new(2093, 3, 31), "T-RS06", ReceiptSummaryAxis.Month);
        var balance = await WithAsync(sp => sp.GetRequiredService<ReceivableBalanceService>().BuildAsync(
            new ReceivableBalanceQuery(new(2093, 3, 1), CustomerCodeFrom: "T-RS06", CustomerCodeTo: "T-RS06")));

        Assert.Equal(2_040m, summary.Total.Amount);
        Assert.Equal(balance.Total.ReceiptTotal, summary.Total.Amount);
    }

    [Fact]
    public async Task 現金売りと現金払戻しを含めても売掛金残高一覧表の入金の列と一致する()
    {
        var customer = new Customer { Code = "T-RS08", Name = "入金集計の現金の会社", ClosingDayValues = [20], SettlementType = SettlementType.Cash };
        await DbAsync(async db =>
        {
            db.Add(customer);
            return await db.SaveChangesAsync();
        });
        var productId = await DbAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());
        async Task SaleAsync(DateOnly date, decimal price, LineBehavior behavior)
        {
            var categoryId = await DbAsync(db => db.LineCategories
                .Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == behavior).Select(c => c.Id).FirstAsync());
            await WithAsync(sp => sp.GetRequiredService<DirectSaleService>().CreateDirectAsync(new DirectSaleInput
            {
                CustomerId = customer.Id,
                SalesDate = date,
                Lines = [new() { LineCategoryId = categoryId, ProductId = productId, Quantity = 1, UnitPrice = price }],
            }));
        }

        await SaleAsync(new(2089, 3, 5), 1_000, LineBehavior.Normal);
        // 返品の現金売り（現金払戻し）は、赤伝ではないマイナスの入金になる。
        await SaleAsync(new(2089, 3, 6), 500, LineBehavior.Return);

        var summary = await BuildAsync(new(2089, 3, 1), new(2089, 3, 31), "T-RS08", ReceiptSummaryAxis.Month);
        var balance = await WithAsync(sp => sp.GetRequiredService<ReceivableBalanceService>().BuildAsync(
            new ReceivableBalanceQuery(new(2089, 3, 1), CustomerCodeFrom: "T-RS08", CustomerCodeTo: "T-RS08")));

        // 現金売り +1,100、現金払戻し −550。件数は2枚（払戻しは赤伝ではないので+1）。
        Assert.Equal(new ReceiptSummaryAmounts(2, 550m), summary.Total);
        Assert.Equal(balance.Total.ReceiptTotal, summary.Total.Amount);
    }

    [Fact]
    public async Task うるう日は前年の2月28日の行に重なり2月29日始まりでは前年の2月28日を重ねない()
    {
        var customer = await CustomerAsync("T-RS09");
        await ReceiptAsync(customer, new(2096, 2, 29), 100);
        await ReceiptAsync(customer, new(2095, 2, 28), 50);

        var february = await BuildAsync(new(2096, 2, 1), new(2096, 2, 29), "T-RS09", ReceiptSummaryAxis.Day, compare: true);
        Assert.False(february.PreviousStartsAfterHeading);
        Assert.Equal(["2096/02/28", "2096/02/29"], february.Groups.Select(g => g.Label));
        Assert.Equal([50m, 0m], february.Groups.Select(g => g.PreviousAmount));

        var fromLeapDay = await BuildAsync(new(2096, 2, 29), new(2096, 3, 31), "T-RS09", ReceiptSummaryAxis.Day, compare: true);
        Assert.True(fromLeapDay.PreviousStartsAfterHeading);
        Assert.Equal(0m, fromLeapDay.PreviousAmount);
        Assert.Equal(100m, fromLeapDay.Total.Amount);
    }

    [Fact]
    public async Task 二段の軸と前年同期を組み合わせると前年にだけある組み合わせも出て小計に前年同期が付く()
    {
        var customer = await CustomerAsync("T-RS10");
        await ReceiptAsync(customer, new(2089, 4, 5), 100);
        await ReceiptAsync(customer, new(2088, 4, 5), 40, "02");
        await ReceiptAsync(customer, new(2088, 4, 6), 10);

        var model = await BuildAsync(new(2089, 4, 1), new(2089, 4, 30), "T-RS10", ReceiptSummaryAxis.Month, ReceiptSummaryAxis.Category, compare: true);

        var group = Assert.Single(model.Groups);
        Assert.Equal(100m, group.Amounts.Amount);
        Assert.Equal(50m, group.PreviousAmount);
        Assert.Equal(["振込", "現金"], group.Rows.Select(r => r.Label));
        Assert.Equal([100m, 0m], group.Rows.Select(r => r.Amounts.Amount));
        Assert.Equal([10m, 40m], group.Rows.Select(r => r.PreviousAmount));
        Assert.Equal(50m, model.PreviousAmount);
    }

    [Fact]
    public async Task 条件の誤りのメッセージは入金日で出す()
    {
        var ex = await Assert.ThrowsAsync<DomainException>(() => BuildAsync(new(2092, 3, 31), new(2092, 3, 1), "T-RS01", ReceiptSummaryAxis.Day));
        Assert.Equal("入金日の開始は、終了以前の日付にしてください。", ex.Message);
        var compare = await Assert.ThrowsAsync<DomainException>(() => BuildAsync(new(1, 3, 1), new(1, 3, 31), "T-RS01", ReceiptSummaryAxis.Day, compare: true));
        Assert.Equal("前年同期と比べられる入金日の範囲を指定してください。", compare.Message);
    }

    [Fact]
    public async Task 比べないときは前年にだけある区分を出さず前年の値も持たない()
    {
        var customer = await CustomerAsync("T-RS14");
        await ReceiptAsync(customer, new(2095, 3, 5), 1_000);
        await ReceiptAsync(customer, new(2094, 3, 5), 700, "02");

        var plain = await BuildAsync(new(2095, 3, 1), new(2095, 3, 31), "T-RS14", ReceiptSummaryAxis.Category);

        var group = Assert.Single(plain.Groups);
        Assert.Equal("振込", group.Label);
        Assert.Null(group.PreviousAmount);
        Assert.Null(plain.PreviousAmount);
        Assert.Null(plain.Difference);
        Assert.False(plain.Compare);

        // 比べると、前年にだけある区分（現金）が、今の金額0の行で出る。
        var compared = await BuildAsync(new(2095, 3, 1), new(2095, 3, 31), "T-RS14", ReceiptSummaryAxis.Category, compare: true);
        Assert.Equal(2, compared.Groups.Count);
        Assert.Equal(700m, Assert.Single(compared.Groups, g => g.Amounts.Amount == 0).PreviousAmount);
        Assert.Equal(700m, compared.PreviousAmount);
    }

    [Fact]
    public async Task 二段の軸と前年同期のPDFが出る()
    {
        var customer = await CustomerAsync("T-RS15");
        await ReceiptAsync(customer, new(2096, 3, 5), 1_000);
        await ReceiptAsync(customer, new(2095, 3, 5), 400, "02");
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("sales@demo.local");

        var pdf = await client.GetByteArrayAsync(new Uri(
            "/ReceiptSummary/Pdf?from=2096-03-01&to=2096-03-31&first=Customer&second=Category&compare=true&customerCodeFrom=T-RS15&customerCodeTo=T-RS15", UriKind.Relative));

        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
    }

    [Fact]
    public async Task 条件が正しくないと業務エラーにする()
    {
        await Assert.ThrowsAsync<DomainException>(() => BuildAsync(new(2092, 3, 31), new(2092, 3, 1), "T-RS01", ReceiptSummaryAxis.Day));
        await Assert.ThrowsAsync<DomainException>(() => BuildAsync(new(2092, 3, 1), new(2092, 3, 31), "T-RS01", ReceiptSummaryAxis.Day, ReceiptSummaryAxis.Day));
        await Assert.ThrowsAsync<DomainException>(() => BuildAsync(new(2092, 3, 1), new(2092, 3, 31), "T-RS01", (ReceiptSummaryAxis)99));
        await Assert.ThrowsAsync<DomainException>(() => BuildAsync(new(1, 3, 1), new(1, 3, 31), "T-RS01", ReceiptSummaryAxis.Day, compare: true));
    }

    [Fact]
    public async Task 画面とCSVとPDFが出る()
    {
        var customer = await CustomerAsync("T-RS07");
        await ReceiptAsync(customer, new(2091, 3, 5), 1_234);
        await ReceiptAsync(customer, new(2090, 3, 5), 1_000);
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("sales@demo.local");
        const string Query = "from=2091-03-01&to=2091-03-31&first=Category&customerCodeFrom=T-RS07&customerCodeTo=T-RS07&compare=true";

        var html = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri($"/ReceiptSummary?{Query}", UriKind.Relative)));
        Assert.Contains("区分別", html, StringComparison.Ordinal);
        Assert.Contains("1,234", html, StringComparison.Ordinal);
        Assert.Contains("id=\"previousPeriod\"", html, StringComparison.Ordinal);
        Assert.Contains("+234", html, StringComparison.Ordinal);

        var csv = Encoding.UTF8.GetString(await client.GetByteArrayAsync(new Uri($"/ReceiptSummary/Csv?{Query}", UriKind.Relative)));
        var rows = csv.TrimStart('﻿').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(["区分,件数,入金額,前年同期,増減,前年比（%）", "振込,1,1234,1000,234,123.4"], rows);

        var pdf = await client.GetByteArrayAsync(new Uri($"/ReceiptSummary/Pdf?{Query}", UriKind.Relative));
        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));

        var invalid = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri("/ReceiptSummary?from=abc&to=2091-03-31", UriKind.Relative)));
        Assert.Contains("入金日の範囲を指定してください。", invalid, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/ReceiptSummary/Csv?from=abc&to=x", UriKind.Relative))).StatusCode);
    }

    [Fact]
    public async Task 二段の軸のCSVは1段目と2段目を別の列にして比較の列はつけない()
    {
        var customer = await CustomerAsync("T-RS13");
        await ReceiptAsync(customer, new(2094, 3, 5), 1_000);
        await ReceiptAsync(customer, new(2094, 3, 6), 300, "02");
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("sales@demo.local");

        var csv = Encoding.UTF8.GetString(await client.GetByteArrayAsync(new Uri(
            "/ReceiptSummary/Csv?from=2094-03-01&to=2094-03-31&first=Customer&second=Category&customerCodeFrom=T-RS13&customerCodeTo=T-RS13", UriKind.Relative)));
        var rows = csv.TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal("請求先,区分,件数,入金額", rows[0]);
        Assert.Equal(3, rows.Length);
        Assert.Single(rows[1..], r => r.StartsWith("T-RS13 ", StringComparison.Ordinal) && r.EndsWith(",1,1000", StringComparison.Ordinal));
        Assert.Single(rows[1..], r => r.StartsWith("T-RS13 ", StringComparison.Ordinal) && r.EndsWith(",1,300", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 画面の表は小計と合計と赤字とリンクを出す()
    {
        var customer = await CustomerAsync("T-RS16");
        // 前年：振込1000・現金700・現金500（500は今年に赤伝で取り消す）。今年：振込1000・現金300。
        await ReceiptAsync(customer, new(2096, 3, 5), 1_000);
        await ReceiptAsync(customer, new(2096, 3, 5), 700, "02");
        var cancelled = await ReceiptAsync(customer, new(2096, 3, 10), 500, "02");
        await ReceiptAsync(customer, new(2097, 3, 5), 1_000);
        await ReceiptAsync(customer, new(2097, 3, 6), 300, "02");
        await ReverseReceiptAsync(cancelled, new(2097, 3, 10));
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("sales@demo.local");

        var html = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri(
            "/ReceiptSummary?from=2097-03-01&to=2097-03-31&first=Customer&second=Category&compare=true&customerCodeFrom=T-RS16&customerCodeTo=T-RS16", UriKind.Relative)));

        Assert.Contains("id=\"receiptSummary\"", html, StringComparison.Ordinal);
        // 1段目の小計の行と、合計の行（軸の列2つ分をまたぐ）。
        Assert.Contains("<tr class=\"fw-semibold table-secondary\">", html, StringComparison.Ordinal);
        Assert.Matches("<td colspan=\"2\">T-RS16 [^<]*　小計</td>", html);
        Assert.Contains("<td colspan=\"2\">合計</td>", html, StringComparison.Ordinal);
        // 現金は、今年 300 − 500（赤伝）= -200 で、入金額が赤字になる。前年は 700 + 500 = 1,200、増減は -1,400 で赤字。
        Assert.Matches("text-end text-danger\">-200</td>", html);
        Assert.Matches("text-end text-danger\">-1,400</td>", html);
        // 振込は前年と同じ金額で、増減0は赤字にならない。
        Assert.Matches("<td class=\"text-end ?\">0</td>", html);
        // PDF と CSV のリンクは、今の条件を引き継ぐ。
        Assert.Matches("href=\"/ReceiptSummary/Pdf\\?[^\"]*compare=true", html);
        Assert.Matches("href=\"/ReceiptSummary/Csv\\?[^\"]*compare=true", html);
    }

    [Fact]
    public async Task 行がないときは案内を出し表の列数をまたぎ合計の行を出さない()
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("sales@demo.local");
        const string None = "customerCodeFrom=ZZZ-NONE&customerCodeTo=ZZZ-NONE";

        // 入金集計：軸の列2つ + 件数・入金額 + 前年同期の3列 = 7列。
        var receipt = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri(
            $"/ReceiptSummary?from=2097-03-01&to=2097-03-31&first=Customer&second=Category&compare=true&{None}", UriKind.Relative)));
        Assert.Contains("<td colspan=\"7\" class=\"text-center text-muted py-4\">この条件の入金はありません。</td>", receipt, StringComparison.Ordinal);
        Assert.DoesNotContain("<tfoot", receipt, StringComparison.Ordinal);

        // 売上集計：軸の列 + 伝票数・税抜・消費税・税込 = 5列。商品の軸なら、軸の列 + 伝票数・数量・税抜 = 4列。
        var sales = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri($"/SalesSummary?from=2097-03-01&to=2097-03-31&first=Customer&{None}", UriKind.Relative)));
        Assert.Contains("<td colspan=\"5\" class=\"text-center text-muted py-4\">この条件の売上はありません。</td>", sales, StringComparison.Ordinal);
        Assert.DoesNotContain("<tfoot", sales, StringComparison.Ordinal);
        var product = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri($"/SalesSummary?from=2097-03-01&to=2097-03-31&first=Product&{None}", UriKind.Relative)));
        Assert.Contains("<td colspan=\"4\" class=\"text-center text-muted py-4\">", product, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 開始日が2月29日の注記は売上集計と入金集計の両方に出る()
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("sales@demo.local");

        var receipt = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri(
            "/ReceiptSummary?from=2028-02-29&to=2028-03-31&first=Day&compare=true&customerCodeFrom=ZZZ-NONE&customerCodeTo=ZZZ-NONE", UriKind.Relative)));
        Assert.Contains("id=\"leapNote\"", receipt, StringComparison.Ordinal);
        Assert.Contains("入金日の開始が2月29日のため、前年の2月28日の入金は前年同期に含みません。", receipt, StringComparison.Ordinal);

        var sales = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri(
            "/SalesSummary?from=2028-02-29&to=2028-03-31&first=Day&compare=true&customerCodeFrom=ZZZ-NONE&customerCodeTo=ZZZ-NONE", UriKind.Relative)));
        Assert.Contains("id=\"previousPeriod\"", sales, StringComparison.Ordinal);
        Assert.Contains("id=\"leapNote\"", sales, StringComparison.Ordinal);
        Assert.Contains("売上日の開始が2月29日のため、前年の2月28日の売上は前年同期に含みません。", sales, StringComparison.Ordinal);
    }
}
