using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using BusinessCore.Application.Reports;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>売上明細一覧（絞り込み、並びと小計、赤伝・返品、ページ、出力）の確認。2030年3月の売上で確かめる。</summary>
public class SalesDetailListTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private static readonly DateOnly From = new(2030, 3, 1);
    private static readonly DateOnly To = new(2030, 3, 31);

    private async Task<int> CustomerAsync(string code)
    {
        var customer = new Customer { Code = code, Name = $"明細の会社{code}", ClosingDayValues = [10, 20] };
        await DbAsync(async db =>
        {
            db.Add(customer);
            return await db.SaveChangesAsync();
        });
        return customer.Id;
    }

    private async Task<int> EmployeeAsync(string code)
    {
        var employee = new Employee { Code = code, Name = $"担当{code}" };
        await DbAsync(async db =>
        {
            db.Add(employee);
            return await db.SaveChangesAsync();
        });
        return employee.Id;
    }

    /// <summary>10%の直接売上を、商品コードを指定して登録する（商品コードが null なら、品名を直接入力した行）。</summary>
    private async Task<int> SaleAsync(
        int customerId, DateOnly date, decimal price, string? productCode = "P-2003", int? staffId = null, LineBehavior behavior = LineBehavior.Normal)
    {
        var productId = productCode is null ? (int?)null : await DbAsync(db => db.Products.Where(p => p.Code == productCode).Select(p => p.Id).SingleAsync());
        var categoryId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == behavior).Select(c => c.Id).FirstAsync());
        return await WithAsync(sp => sp.GetRequiredService<DirectSaleService>().CreateDirectAsync(new DirectSaleInput
        {
            CustomerId = customerId,
            SalesDate = date,
            StaffEmployeeId = staffId,
            Lines = [new() { LineCategoryId = categoryId, ProductId = productId, ProductName = productId is null ? "手入力の品" : null, Quantity = 1, UnitPrice = price }],
        }));
    }

    private Task<SalesDetailListModel> BuildAsync(SalesDetailListQuery query)
        => WithAsync(sp => sp.GetRequiredService<SalesDetailListService>().BuildAsync(query));

    private static SalesDetailListQuery Only(string from, string to, SalesDetailSort sort = SalesDetailSort.Date, string? product = null, string? staff = null)
        => new(From, To, sort, staff, from, to, product);

    private static IEnumerable<SalesDetailLine> Lines(SalesDetailListModel model) => model.Entries.Where(e => e.Line is not null).Select(e => e.Line!);

    [Fact]
    public async Task 期間と得意先と担当者と商品で絞り込み期間の外は含めない()
    {
        var staff = await EmployeeAsync("T-LE1");
        var a = await CustomerAsync("T-SL01");
        var b = await CustomerAsync("T-SL02");
        await SaleAsync(a, new(2030, 3, 5), 1_000, "P-2003", staff);
        await SaleAsync(a, new(2030, 3, 6), 500, "P-2001");
        await SaleAsync(b, new(2030, 3, 7), 300, "P-2003", staff);
        await SaleAsync(a, new(2030, 4, 1), 9_000, "P-2003", staff);
        await SaleAsync(a, new(2030, 2, 28), 8_000, "P-2003", staff);

        var all = await BuildAsync(Only("T-SL01", "T-SL02"));
        Assert.Equal(3, Lines(all).Count());
        Assert.Equal(1_800m, all.Total.Amount);

        var oneCustomer = await BuildAsync(Only("T-SL01", "T-SL01"));
        Assert.Equal(2, Lines(oneCustomer).Count());

        var byStaff = await BuildAsync(Only("T-SL01", "T-SL02", staff: "T-LE1"));
        Assert.Equal([1_000m, 300m], Lines(byStaff).Select(l => l.Amount));
        Assert.Contains("T-LE1", byStaff.Conditions, StringComparison.Ordinal);

        var byProduct = await BuildAsync(Only("T-SL01", "T-SL02", product: "P-2001"));
        Assert.Equal(500m, Assert.Single(Lines(byProduct)).Amount);
    }

    [Fact]
    public async Task 赤伝と返品の明細はマイナスで出て取り消した売上の合計は0になる()
    {
        var customerId = await CustomerAsync("T-SL03");
        var original = await SaleAsync(customerId, new(2030, 3, 5), 1_000);
        await WithAsync(sp => sp.GetRequiredService<SalesSlipService>().ReverseAsync(original, new(2030, 3, 6), string.Empty));
        await SaleAsync(customerId, new(2030, 3, 10), 400, behavior: LineBehavior.Return);

        var model = await BuildAsync(Only("T-SL03", "T-SL03"));

        var lines = Lines(model).ToList();
        Assert.Equal(3, lines.Count);
        Assert.Equal([1_000m, -1_000m, -400m], lines.Select(l => l.Amount));
        Assert.Equal("赤伝", lines[1].Note);
        Assert.Equal(-400m, model.Total.Amount);
        Assert.Equal(3, model.Total.Count);
    }

    [Fact]
    public async Task 調整の行は数量と単価を空にして消費税のみの調整額を備考に出す()
    {
        var customerId = await CustomerAsync("T-SL06");
        var original = await SaleAsync(customerId, new(2030, 3, 5), 1_000);
        var number = await DbAsync(db => db.SalesSlips.Where(s => s.Id == original).Select(s => s.SlipNumber).SingleAsync());
        foreach (var (behavior, amount) in new[] { (LineBehavior.AmountAdjust, -100m), (LineBehavior.TaxAdjust, 50m) })
        {
            var categoryId = await DbAsync(db => db.LineCategories.Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == behavior).Select(c => c.Id).FirstAsync());
            await WithAsync(sp => sp.GetRequiredService<DirectSaleService>().CreateDirectAsync(new DirectSaleInput
            {
                CustomerId = customerId,
                SalesDate = new(2030, 3, 6),
                Lines = [new() { LineCategoryId = categoryId, Amount = amount, RelatedSlipNumber = number, ProductName = "調整" }],
            }));
        }

        var lines = Lines(await BuildAsync(Only("T-SL06", "T-SL06"))).ToList();

        Assert.Equal(3, lines.Count);
        Assert.NotNull(lines[0].Quantity);
        Assert.All(lines.Skip(1), l => Assert.True(l.Quantity is null && l.UnitPrice is null && l.Unit.Length == 0));
        Assert.Equal([-100m, 0m], lines.Skip(1).Select(l => l.Amount));
        Assert.Contains($"元伝票 {number}", lines[1].Note, StringComparison.Ordinal);
        Assert.Contains("消費税のみ +50 円", lines[2].Note, StringComparison.Ordinal);
        Assert.DoesNotContain("消費税のみ", lines[1].Note, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 返品は数量の小計から引かれ商品コードは全角でも探せる()
    {
        var customerId = await CustomerAsync("T-SL07");
        await SaleAsync(customerId, new(2030, 3, 5), 1_000);
        await SaleAsync(customerId, new(2030, 3, 6), 1_000);
        await SaleAsync(customerId, new(2030, 3, 7), 400, behavior: LineBehavior.Return);

        // 商品の指定は、全角・小文字でもマスタのコードに直して探す。
        var model = await BuildAsync(Only("T-SL07", "T-SL07", SalesDetailSort.Product, product: "ｐ－２００３"));

        Assert.Equal(3, Lines(model).Count());
        Assert.Equal(1m, model.Total.Quantity); // 売上2 - 返品1
        Assert.Equal(1m, model.Entries.Single(e => e.IsSubtotal).Totals!.Quantity);
        Assert.Equal(1_600m, model.Total.Amount);
        Assert.StartsWith("P-2003 ", model.Entries.Single(e => e.IsSubtotal).Label, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ケースで売った数量は基本単位に換算して小計し明細は伝票の単位のまま出る()
    {
        // ペーパーフィルター（P-2003）は箱が基本単位で、ケース＝10箱。
        var customerId = await CustomerAsync("T-SL08");
        var productId = await DbAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());
        var sales = await DbAsync(db => db.LineCategories.Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == LineBehavior.Normal).Select(c => c.Id).FirstAsync());
        var returns = await DbAsync(db => db.LineCategories.Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == LineBehavior.Return).Select(c => c.Id).FirstAsync());
        async Task SellAsync(DateOnly date, int category, decimal quantity, string? unit, decimal? conversion, decimal price)
            => await WithAsync(sp => sp.GetRequiredService<DirectSaleService>().CreateDirectAsync(new DirectSaleInput
            {
                CustomerId = customerId,
                SalesDate = date,
                Lines = [new() { LineCategoryId = category, ProductId = productId, Quantity = quantity, UnitPrice = price, ProductUnit = unit, ConversionQuantity = conversion }],
            }));

        await SellAsync(new(2030, 3, 5), sales, 2, "ケース", 10, 1_050);   // 20箱
        await SellAsync(new(2030, 3, 6), sales, 3, null, null, 105);       // 3箱
        await SellAsync(new(2030, 3, 7), returns, 1, "ケース", 10, 1_050); // 返品 10箱

        var model = await BuildAsync(Only("T-SL08", "T-SL08", SalesDetailSort.Product));

        // 明細は、伝票に書いた単位と数量のまま。
        var lines = Lines(model).ToList();
        Assert.Equal([2m, 3m, 1m], lines.Select(l => l.Quantity!.Value));
        Assert.Equal("ケース", lines[0].Unit);
        Assert.Equal("ケース", lines[2].Unit);
        // 小計・合計は基本単位（箱）に直して足す: 20 + 3 - 10 = 13。
        var subtotal = model.Entries.Single(e => e.IsSubtotal).Totals!;
        Assert.Equal(13m, subtotal.Quantity);
        Assert.Equal(13m, model.Total.Quantity);
        Assert.Equal("箱", model.Total.QuantityUnit);
        Assert.Equal(2_100m + 315m - 1_050m, model.Total.Amount);
    }

    [Fact]
    public async Task 並びごとに明細の順と小計と合計がそろう()
    {
        var a = await CustomerAsync("T-SL04");
        var b = await CustomerAsync("T-SL05");
        await SaleAsync(a, new(2030, 3, 5), 1_000, "P-2003");
        await SaleAsync(a, new(2030, 3, 6), 500, "P-2001");
        await SaleAsync(a, new(2030, 3, 2), 200, "P-2003");
        await SaleAsync(b, new(2030, 3, 1), 300, "P-2001");
        // 品名を直接入力できるのは、手数料など商品のない区分の行。
        await SaleAsync(b, new(2030, 3, 3), 50, null, behavior: LineBehavior.Fee);

        // 売上日順：小計なし。
        var byDate = await BuildAsync(Only("T-SL04", "T-SL05"));
        Assert.All(byDate.Entries, e => Assert.False(e.IsSubtotal));
        Assert.Equal([300m, 200m, 50m, 1_000m, 500m], Lines(byDate).Select(l => l.Amount));
        Assert.Equal(new SalesDetailTotals(5, null, string.Empty, 2_050m), byDate.Total);

        // 得意先別：得意先ごとに、売上日の順に並べて小計。
        var byCustomer = await BuildAsync(Only("T-SL04", "T-SL05", SalesDetailSort.Customer));
        Assert.Equal(7, byCustomer.Entries.Count);
        Assert.Equal([200m, 1_000m, 500m, 1_700m, 300m, 50m, 350m], byCustomer.Entries.Select(Amount));
        Assert.Equal([3, 2], byCustomer.Entries.Where(e => e.IsSubtotal).Select(e => e.Totals!.Count));
        Assert.EndsWith("小計", byCustomer.Entries[3].Label, StringComparison.Ordinal);

        // 商品別：商品コードの順で、品名を直接入力した行（商品なし）は最後。数量は商品が1つの小計だけ。
        var byProduct = await BuildAsync(Only("T-SL04", "T-SL05", SalesDetailSort.Product));
        Assert.Equal([300m, 500m, 800m, 200m, 1_000m, 1_200m, 50m, 50m], byProduct.Entries.Select(Amount));
        var productTotals = byProduct.Entries.Where(e => e.IsSubtotal).Select(e => e.Totals!).ToList();
        Assert.Equal([2m, 2m, null], productTotals.Select(t => t.Quantity));
        Assert.Contains("商品なし", byProduct.Entries[^1].Label, StringComparison.Ordinal);

        // 得意先別・商品別：商品の小計（段1）と、得意先の小計（段2）。小計の合計が上の段と一致する。
        var both = await BuildAsync(Only("T-SL04", "T-SL05", SalesDetailSort.CustomerProduct));
        Assert.Equal(
            [500m, 500m, 200m, 1_000m, 1_200m, 1_700m, 300m, 300m, 50m, 50m, 350m],
            both.Entries.Select(Amount));
        Assert.Equal([1, 1, 2, 1, 1, 2], both.Entries.Where(e => e.IsSubtotal).Select(e => e.Level));
        foreach (var customer in new[] { "T-SL04", "T-SL05" })
        {
            var rows = both.Entries.Where(e => e.Line?.CustomerCode == customer).Sum(e => e.Line!.Amount);
            var levelTwo = both.Entries.Single(e => e.Level == 2 && e.Label.StartsWith(customer, StringComparison.Ordinal));
            Assert.Equal(rows, levelTwo.Totals!.Amount);
        }

        Assert.Equal(2_050m, both.Entries.Where(e => e.Level == 2).Sum(e => e.Totals!.Amount));
        Assert.Equal(2_050m, both.Total.Amount);
    }

    private static decimal Amount(SalesDetailEntry entry) => entry.Line?.Amount ?? entry.Totals!.Amount;

    [Fact]
    public async Task 条件の誤りは受け付けない()
    {
        await Assert.ThrowsAsync<DomainException>(() => BuildAsync(new SalesDetailListQuery(To, From)));
        await Assert.ThrowsAsync<DomainException>(() => BuildAsync(new SalesDetailListQuery(From, To, (SalesDetailSort)99)));
        await Assert.ThrowsAsync<DomainException>(() => BuildAsync(new SalesDetailListQuery(From, To, ProductCode: "NONE-X")));
        await Assert.ThrowsAsync<DomainException>(() => BuildAsync(new SalesDetailListQuery(From, To, StaffCode: "NONE-X")));
    }

    [Fact]
    public async Task 画面は100行ずつのページに分かれ小計は全件分でCSVとPDFが出る()
    {
        var customerId = await CustomerAsync("T-SL10");
        var categoryId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == LineBehavior.Normal).Select(c => c.Id).FirstAsync());
        var productId = await DbAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());
        // 伝票は1枚50行までなので、3枚で101行（明細101行＋得意先の小計1行＝102行で、2ページになる）。
        foreach (var count in new[] { 50, 50, 1 })
        {
            await WithAsync(sp => sp.GetRequiredService<DirectSaleService>().CreateDirectAsync(new DirectSaleInput
            {
                CustomerId = customerId,
                SalesDate = new(2030, 3, 5),
                Lines = Enumerable.Range(1, count).Select(_ => new SalesOrderLineInput { LineCategoryId = categoryId, ProductId = productId, Quantity = 1, UnitPrice = 10 }).ToList(),
            }));
        }

        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("sales@demo.local");
        const string Query = "from=2030-03-01&to=2030-03-31&customerCodeFrom=T-SL10&customerCodeTo=T-SL10&sort=Customer";

        var page1 = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri($"/SalesDetails?{Query}", UriKind.Relative)));
        Assert.Equal(100, Regex.Count(page1, "<td class=\"text-nowrap\">2030/03/05</td>"));
        Assert.DoesNotContain("　小計", page1, StringComparison.Ordinal);
        var page2 = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri($"/SalesDetails?{Query}&page=2", UriKind.Relative)));
        Assert.Equal(1, Regex.Count(page2, "<td class=\"text-nowrap\">2030/03/05</td>"));
        Assert.Contains("　小計", page2, StringComparison.Ordinal);
        Assert.Contains("101件", page2, StringComparison.Ordinal);
        Assert.Contains("全 101 件", page2, StringComparison.Ordinal); // ページ送りの件数は、小計の行を数えない
        Assert.Contains("1,010", page2, StringComparison.Ordinal);

        var csv = Encoding.UTF8.GetString(await client.GetByteArrayAsync(new Uri($"/SalesDetails/Csv?{Query}", UriKind.Relative)));
        var rows = csv.TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("売上日,伝票番号,行,得意先コード,得意先名,商品コード,商品名,区分,数量,単位,単価,金額（税抜）,税区分,備考,単価の基準,基準の金額", rows[0]);
        Assert.Equal(102, rows.Length);
        Assert.StartsWith("2030/03/05,", rows[1], StringComparison.Ordinal);
        Assert.Contains(",T-SL10,", rows[1], StringComparison.Ordinal);

        var pdf = await client.GetByteArrayAsync(new Uri($"/SalesDetails/Pdf?{Query}", UriKind.Relative));
        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));

        var denied = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var response = await denied.GetAsync(new Uri("/SalesDetails", UriKind.Relative));
        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
    }
}
