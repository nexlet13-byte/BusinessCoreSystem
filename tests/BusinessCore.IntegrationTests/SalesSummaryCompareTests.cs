using System.Net;
using System.Text;
using BusinessCore.Application.Reports;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>売上集計の前年同期比（売上日の範囲を1年前にずらした期間と比べる）の確認。2029年を今の期間、2028年（うるう年）を前年同期にして作る。</summary>
public class SalesSummaryCompareTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private static readonly DateOnly MarchFrom = new(2029, 3, 1);
    private static readonly DateOnly MarchTo = new(2029, 3, 31);

    private async Task<int> CustomerAsync(string code)
    {
        var customer = new Customer { Code = code, Name = $"前年比の会社{code}", ClosingDayValues = [10, 20] };
        await DbAsync(async db =>
        {
            db.Add(customer);
            return await db.SaveChangesAsync();
        });
        return customer.Id;
    }

    private async Task SaleAsync(int customerId, DateOnly date, decimal price, string productCode = "P-2003", int? staffId = null)
    {
        var productId = await DbAsync(db => db.Products.Where(p => p.Code == productCode).Select(p => p.Id).SingleAsync());
        var categoryId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == LineBehavior.Normal).Select(c => c.Id).FirstAsync());
        await WithAsync(sp => sp.GetRequiredService<DirectSaleService>().CreateDirectAsync(new DirectSaleInput
        {
            CustomerId = customerId,
            SalesDate = date,
            StaffEmployeeId = staffId,
            Lines = [new() { LineCategoryId = categoryId, ProductId = productId, Quantity = 1, UnitPrice = price }],
        }));
    }

    /// <summary>区分の扱いを指定して売上の明細を1行だけの直接売上を登録する（返品など）。</summary>
    private async Task LineAsync(int customerId, DateOnly date, LineBehavior behavior, decimal price)
    {
        var productId = await DbAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());
        var categoryId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == behavior).Select(c => c.Id).FirstAsync());
        await WithAsync(sp => sp.GetRequiredService<DirectSaleService>().CreateDirectAsync(new DirectSaleInput
        {
            CustomerId = customerId,
            SalesDate = date,
            Lines = [new() { LineCategoryId = categoryId, ProductId = productId, Quantity = 1, UnitPrice = price }],
        }));
    }

    private Task<SalesSummaryModel> BuildAsync(SalesSummaryQuery query)
        => WithAsync(sp => sp.GetRequiredService<SalesSummaryService>().BuildAsync(query));

    [Fact]
    public async Task 前年同期と増減と前年比を出し前年だけの得意先は今の金額0の行で出す()
    {
        var up = await CustomerAsync("T-YY01");
        var gone = await CustomerAsync("T-YY02");
        var fresh = await CustomerAsync("T-YY03");
        await SaleAsync(up, new(2029, 3, 5), 1_000);
        await SaleAsync(up, new(2028, 3, 5), 800);
        await SaleAsync(gone, new(2028, 3, 10), 500);
        await SaleAsync(fresh, new(2029, 3, 20), 300);
        // 期間の外（前年の4月、今年の4月）は含めない。
        await SaleAsync(up, new(2028, 4, 1), 9_000);
        await SaleAsync(up, new(2029, 4, 1), 9_000);

        var model = await BuildAsync(new SalesSummaryQuery(
            MarchFrom, MarchTo, SalesSummaryAxis.Customer, CustomerCodeFrom: "T-YY01", CustomerCodeTo: "T-YY03", Compare: true));

        Assert.True(model.Compare);
        Assert.Equal(new ReportPeriod(new(2028, 3, 1), new(2028, 3, 31)), model.PreviousPeriod);
        Assert.Equal(3, model.Groups.Count);

        var a = model.Groups[0];
        Assert.Equal(1_000m, a.Amounts.Amount);
        Assert.Equal(800m, a.PreviousAmount);
        Assert.Equal(200m, a.Difference);
        Assert.Equal(1.25m, a.Ratio);

        // 前年だけの得意先：今の金額と伝票数は0。前年比は0%。
        var b = model.Groups[1];
        Assert.Equal(0m, b.Amounts.Amount);
        Assert.Equal(0, b.Amounts.Count);
        Assert.Equal(500m, b.PreviousAmount);
        Assert.Equal(-500m, b.Difference);
        Assert.Equal(0m, b.Ratio);

        // 今年だけの得意先：前年同期は0なので、前年比は比べられない。
        var c = model.Groups[2];
        Assert.Equal(300m, c.Amounts.Amount);
        Assert.Equal(0m, c.PreviousAmount);
        Assert.Null(c.Ratio);
        Assert.Equal("－", SummaryComparison.RatioText(c.Ratio));

        Assert.Equal(1_300m, model.Total.Amount);
        Assert.Equal(1_300m, model.PreviousAmount);
        Assert.Equal(0m, model.Difference);
        Assert.Equal(1m, model.Ratio);
        Assert.Equal("125.0%", SummaryComparison.RatioText(a.Ratio));
    }

    [Fact]
    public async Task 比べないときは前年同期の値を持たず今の期間だけを集計する()
    {
        var customerId = await CustomerAsync("T-YY04");
        await SaleAsync(customerId, new(2029, 3, 5), 1_000);
        await SaleAsync(customerId, new(2028, 3, 5), 800);

        var model = await BuildAsync(new SalesSummaryQuery(
            MarchFrom, MarchTo, SalesSummaryAxis.Customer, CustomerCodeFrom: "T-YY04", CustomerCodeTo: "T-YY04"));

        Assert.False(model.Compare);
        Assert.Null(model.PreviousPeriod);
        Assert.Null(model.PreviousAmount);
        var group = Assert.Single(model.Groups);
        Assert.Null(group.PreviousAmount);
        Assert.Null(group.Difference);
        Assert.Null(group.Ratio);
        Assert.Equal(1_000m, model.Total.Amount);
    }

    [Fact]
    public async Task 月と日の軸では前年の日付を1年進めて今の期間の同じ行に重ねる()
    {
        var customerId = await CustomerAsync("T-YY05");
        await SaleAsync(customerId, new(2029, 3, 5), 1_000);
        await SaleAsync(customerId, new(2028, 3, 5), 600);
        await SaleAsync(customerId, new(2028, 3, 20), 400);
        await SaleAsync(customerId, new(2028, 1, 10), 250);

        var byMonth = await BuildAsync(new SalesSummaryQuery(
            new(2029, 1, 1), MarchTo, SalesSummaryAxis.Month, CustomerCodeFrom: "T-YY05", CustomerCodeTo: "T-YY05", Compare: true));
        Assert.Equal(["2029/01", "2029/03"], byMonth.Groups.Select(g => g.Label));
        Assert.Equal(0m, byMonth.Groups[0].Amounts.Amount);
        Assert.Equal(250m, byMonth.Groups[0].PreviousAmount);
        Assert.Equal(1_000m, byMonth.Groups[1].Amounts.Amount);
        Assert.Equal(1_000m, byMonth.Groups[1].PreviousAmount);

        var byDay = await BuildAsync(new SalesSummaryQuery(
            MarchFrom, MarchTo, SalesSummaryAxis.Day, CustomerCodeFrom: "T-YY05", CustomerCodeTo: "T-YY05", Compare: true));
        Assert.Equal(["2029/03/05", "2029/03/20"], byDay.Groups.Select(g => g.Label));
        Assert.Equal(600m, byDay.Groups[0].PreviousAmount);
        Assert.Equal(400m, byDay.Groups[1].PreviousAmount);
        Assert.Equal(0m, byDay.Groups[1].Amounts.Amount);
    }

    [Fact]
    public async Task うるう日の売上は前年同期の2月28日の行に入り月末までの期間は前年の月末まで読む()
    {
        var customerId = await CustomerAsync("T-YY06");
        await SaleAsync(customerId, new(2029, 2, 28), 100);
        await SaleAsync(customerId, new(2028, 2, 28), 200);
        await SaleAsync(customerId, new(2028, 2, 29), 700);

        var model = await BuildAsync(new SalesSummaryQuery(
            new(2029, 2, 1), new(2029, 2, 28), SalesSummaryAxis.Day, CustomerCodeFrom: "T-YY06", CustomerCodeTo: "T-YY06", Compare: true));

        // 2029年2月は28日が月末なので、前年同期は2028年2月29日まで。
        Assert.Equal(new DateOnly(2028, 2, 29), model.PreviousPeriod!.Value.To);
        var day = Assert.Single(model.Groups);
        Assert.Equal("2029/02/28", day.Label);
        Assert.Equal(100m, day.Amounts.Amount);
        Assert.Equal(900m, day.PreviousAmount);
    }

    [Fact]
    public async Task 担当者の絞り込みは前年同期にも効く()
    {
        var staff = new Employee { Code = "T-YE1", Name = "前年比 担当" };
        await DbAsync(async db =>
        {
            db.Add(staff);
            return await db.SaveChangesAsync();
        });
        var customerId = await CustomerAsync("T-YY07");
        await SaleAsync(customerId, new(2029, 3, 5), 1_000, staffId: staff.Id);
        await SaleAsync(customerId, new(2028, 3, 5), 800, staffId: staff.Id);
        await SaleAsync(customerId, new(2028, 3, 6), 5_000);

        var model = await BuildAsync(new SalesSummaryQuery(
            MarchFrom, MarchTo, SalesSummaryAxis.Customer, StaffCode: "T-YE1", CustomerCodeFrom: "T-YY07", CustomerCodeTo: "T-YY07", Compare: true));

        var group = Assert.Single(model.Groups);
        Assert.Equal(1_000m, group.Amounts.Amount);
        Assert.Equal(800m, group.PreviousAmount);
    }

    [Fact]
    public async Task 二段の軸でも前年だけの組み合わせが出て小計と合計に前年同期が入る()
    {
        var customerId = await CustomerAsync("T-YY08");
        await SaleAsync(customerId, new(2029, 3, 5), 1_000, "P-2003");
        await SaleAsync(customerId, new(2028, 3, 5), 400, "P-2003");
        await SaleAsync(customerId, new(2028, 3, 6), 600, "P-2001");

        var model = await BuildAsync(new SalesSummaryQuery(
            MarchFrom, MarchTo, SalesSummaryAxis.Customer, SalesSummaryAxis.Product,
            CustomerCodeFrom: "T-YY08", CustomerCodeTo: "T-YY08", Compare: true));

        var group = Assert.Single(model.Groups);
        Assert.Equal(2, group.Rows.Count);
        Assert.Equal(1_000m, group.Rows.Sum(r => r.Amounts.Amount));
        Assert.Equal(1_000m, group.Rows.Sum(r => r.PreviousAmount));
        // 前年だけの商品は、今の金額0の行で出る。
        var previousOnly = Assert.Single(group.Rows, r => r.Amounts.Amount == 0);
        Assert.Equal(600m, previousOnly.PreviousAmount);
        // 前年だけの行の数量・税額・伝票数は0。今の行の数量に、前年の数量は混ざらない。
        Assert.Equal(new SalesSummaryAmounts(0, 0m, 0m, 0m), previousOnly.Amounts);
        Assert.Equal(1m, Assert.Single(group.Rows, r => r.Amounts.Amount == 1_000).Amounts.Quantity);
        Assert.Equal(1_000m, group.PreviousAmount);
        Assert.Equal(1_000m, model.PreviousAmount);
    }

    [Fact]
    public async Task 画面とCSVとPDFに前年同期の列が出て比較なしの列は変わらない()
    {
        var customerId = await CustomerAsync("T-YY09");
        await SaleAsync(customerId, new(2029, 3, 5), 1_000);
        await SaleAsync(customerId, new(2028, 3, 5), 800);

        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("sales@demo.local");
        const string Base = "from=2029-03-01&to=2029-03-31&customerCodeFrom=T-YY09&customerCodeTo=T-YY09&first=Customer";

        var html = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri($"/SalesSummary?{Base}&compare=true", UriKind.Relative)));
        Assert.Contains("前年同期：2028/03/01〜2028/03/31", html, StringComparison.Ordinal);
        Assert.Contains(">前年比</th>", html, StringComparison.Ordinal);
        Assert.Contains("125.0%", html, StringComparison.Ordinal);
        Assert.Matches("id=\"compare\"[^>]*checked", html);
        Assert.Contains("compare=true", html, StringComparison.Ordinal);
        Assert.Contains("+200", html, StringComparison.Ordinal);

        var csv = Encoding.UTF8.GetString(await client.GetByteArrayAsync(new Uri($"/SalesSummary/Csv?{Base}&compare=true", UriKind.Relative)));
        var rows = csv.TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("得意先,伝票数,売上（税抜）,消費税,売上（税込）,前年同期,増減,前年比（%）", rows[0]);
        Assert.EndsWith(",1,1000,100,1100,800,200,125", Assert.Single(rows[1..]), StringComparison.Ordinal);

        var pdf = await client.GetByteArrayAsync(new Uri($"/SalesSummary/Pdf?{Base}&compare=true", UriKind.Relative));
        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));

        // チェックしなければ、列は出ない。
        var plain = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri($"/SalesSummary?{Base}", UriKind.Relative)));
        Assert.DoesNotContain("前年同期：", plain, StringComparison.Ordinal);
        Assert.DoesNotMatch("id=\"compare\"[^>]*checked", plain);
        Assert.DoesNotContain(">前年比</th>", plain, StringComparison.Ordinal);
        var plainCsv = Encoding.UTF8.GetString(await client.GetByteArrayAsync(new Uri($"/SalesSummary/Csv?{Base}", UriKind.Relative)));
        Assert.Equal("得意先,伝票数,売上（税抜）,消費税,売上（税込）", plainCsv.TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries)[0]);
    }

    [Fact]
    public async Task 開始日が2月29日のときは前年の2月28日を今の期間の外として重ねない()
    {
        var customerId = await CustomerAsync("T-YY10");
        await SaleAsync(customerId, new(2028, 2, 29), 100);
        await SaleAsync(customerId, new(2027, 2, 28), 900);
        await SaleAsync(customerId, new(2027, 3, 5), 300);

        var model = await BuildAsync(new SalesSummaryQuery(
            new(2028, 2, 29), new(2028, 3, 31), SalesSummaryAxis.Day, CustomerCodeFrom: "T-YY10", CustomerCodeTo: "T-YY10", Compare: true));

        // 前年の2月28日は、今の期間（2月29日から）より前の日付に重なるので含めない。
        Assert.Equal(["2028/02/29", "2028/03/05"], model.Groups.Select(g => g.Label));
        Assert.Equal(0m, model.Groups[0].PreviousAmount);
        Assert.Equal(300m, model.Groups[1].PreviousAmount);
        Assert.Equal(300m, model.PreviousAmount);
    }

    [Fact]
    public async Task 前年同期がマイナスのときは増減を出し前年比は比べられない()
    {
        var customerId = await CustomerAsync("T-YY11");
        await SaleAsync(customerId, new(2029, 3, 5), 1_000);
        await SaleAsync(customerId, new(2028, 3, 5), 100);
        await LineAsync(customerId, new(2028, 3, 6), LineBehavior.Return, 500);

        var model = await BuildAsync(new SalesSummaryQuery(
            MarchFrom, MarchTo, SalesSummaryAxis.Customer, CustomerCodeFrom: "T-YY11", CustomerCodeTo: "T-YY11", Compare: true));

        var group = Assert.Single(model.Groups);
        Assert.Equal(-400m, group.PreviousAmount);
        Assert.Equal(1_400m, group.Difference);
        Assert.Null(group.Ratio);
        // 前年の返品の伝票数は、今の伝票数に混ざらない。
        Assert.Equal(1, group.Amounts.Count);
    }

    [Fact]
    public async Task 今も前年も売上がない期間は空で前年同期も0になり西暦1年は比べられない()
    {
        var model = await BuildAsync(new SalesSummaryQuery(
            new(2031, 1, 1), new(2031, 1, 31), SalesSummaryAxis.Customer, Compare: true));
        Assert.True(model.IsEmpty);
        Assert.Equal(0m, model.PreviousAmount);
        Assert.Null(model.Ratio);

        await Assert.ThrowsAsync<BusinessCore.Domain.Common.DomainException>(() => BuildAsync(new SalesSummaryQuery(
            new(1, 1, 1), new(1, 12, 31), SalesSummaryAxis.Day, Compare: true)));
    }

    [Fact]
    public async Task 商品の軸と前年同期のCSVは数量の列があり税の列がない()
    {
        var customerId = await CustomerAsync("T-YY12");
        await SaleAsync(customerId, new(2032, 3, 5), 1_000, "P-2003");
        await SaleAsync(customerId, new(2031, 3, 5), 800, "P-2003");
        await SaleAsync(customerId, new(2031, 3, 6), 300, "P-2001");

        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("sales@demo.local");
        const string Query = "from=2032-03-01&to=2032-03-31&customerCodeFrom=T-YY12&customerCodeTo=T-YY12&first=Customer&second=Product&compare=true";
        var csv = Encoding.UTF8.GetString(await client.GetByteArrayAsync(new Uri($"/SalesSummary/Csv?{Query}", UriKind.Relative)));
        var rows = csv.TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal("得意先,商品,伝票数,数量（基本単位）,売上（税抜）,前年同期,増減,前年比（%）", rows[0]);
        // 今の商品の行は、数量1・売上1000・前年同期800。前年だけの商品の行は、今の金額0（前年同期が正なので、前年比は0%）。
        Assert.Single(rows[1..], r => r.EndsWith(",1,1,1000,800,200,125", StringComparison.Ordinal));
        Assert.Single(rows[1..], r => r.EndsWith(",0,0,0,300,-300,0", StringComparison.Ordinal));
        Assert.Equal(3, rows.Length);
    }

    [Fact]
    public async Task 比べないときは前年にだけ売上のある得意先を出さない()
    {
        var now = await CustomerAsync("T-YY13");
        var onlyBefore = await CustomerAsync("T-YY14");
        await SaleAsync(now, new(2029, 3, 5), 1_000);
        await SaleAsync(onlyBefore, new(2028, 3, 5), 500);
        var plain = new SalesSummaryQuery(MarchFrom, MarchTo, SalesSummaryAxis.Customer, CustomerCodeFrom: "T-YY13", CustomerCodeTo: "T-YY14");

        var many = await WithAsync(sp => sp.GetRequiredService<SalesSummaryService>().BuildManyAsync(
            [plain, plain with { Compare = true }]));

        // 比べない集計には前年だけの得意先がなく、前年の値もない。比べる集計には、今の金額0の行で出る。
        var withoutCompare = Assert.Single(many[0].Groups);
        Assert.Null(withoutCompare.PreviousAmount);
        Assert.Null(many[0].PreviousAmount);
        Assert.Equal(2, many[1].Groups.Count);
        Assert.Equal(500m, Assert.Single(many[1].Groups, g => g.Amounts.Amount == 0).PreviousAmount);
    }

    [Fact]
    public async Task まとめて作る集計は全部の条件を確かめ範囲が違うと断る()
    {
        var good = new SalesSummaryQuery(MarchFrom, MarchTo, SalesSummaryAxis.Customer, CustomerCodeFrom: "T-YY13", CustomerCodeTo: "T-YY13");
        var bad = good with { From = MarchTo, To = MarchFrom };

        // 先頭だけでなく、2件目以降の条件も確かめる。
        var ex = await Assert.ThrowsAsync<DomainException>(() => WithAsync(sp => sp.GetRequiredService<SalesSummaryService>().BuildManyAsync([good, good with { Second = SalesSummaryAxis.Customer }])));
        Assert.Equal("1段目と2段目には、別の軸を選んでください。", ex.Message);
        var dates = await Assert.ThrowsAsync<DomainException>(() => WithAsync(sp => sp.GetRequiredService<SalesSummaryService>().BuildManyAsync([bad])));
        Assert.Equal("売上日の開始は、終了以前の日付にしてください。", dates.Message);

        // 売上日・担当者・得意先の範囲が違う集計は、まとめて作れない。
        foreach (var other in new[]
        {
            good with { To = MarchTo.AddDays(-1) }, good with { From = MarchFrom.AddDays(1) }, good with { StaffCode = "E001" },
            good with { CustomerCodeFrom = "T-YY14" }, good with { CustomerCodeTo = "T-YY14" },
        })
        {
            await Assert.ThrowsAsync<ArgumentException>(() => WithAsync(sp => sp.GetRequiredService<SalesSummaryService>().BuildManyAsync([good, other])));
        }

        Assert.Empty(await WithAsync(sp => sp.GetRequiredService<SalesSummaryService>().BuildManyAsync([])));
    }

    [Fact]
    public async Task 条件の誤りのメッセージは売上日で出す()
    {
        var ex = await Assert.ThrowsAsync<DomainException>(() => BuildAsync(new SalesSummaryQuery(MarchTo, MarchFrom, SalesSummaryAxis.Day)));
        Assert.Equal("売上日の開始は、終了以前の日付にしてください。", ex.Message);
        var compare = await Assert.ThrowsAsync<DomainException>(() => BuildAsync(new SalesSummaryQuery(new(1, 3, 1), new(1, 3, 31), SalesSummaryAxis.Day, Compare: true)));
        Assert.Equal("前年同期と比べられる売上日の範囲を指定してください。", compare.Message);
    }
}
