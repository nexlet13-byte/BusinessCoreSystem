using System.Net;
using System.Text;
using BusinessCore.Application.Masters.Products;
using BusinessCore.Application.Reports;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Tax;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>税区分（輸出免税・不課税・非課税）の、商品の登録、売上、帳票、明細一覧・CSV の確認。2031年4月の売上で確かめる。</summary>
public class TaxCategoryTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private static readonly DateOnly Day = new(2031, 4, 10);

    private async Task<HttpClient> ClientAsync(string userName = "sales@demo.local")
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync(userName);
        return client;
    }

    private async Task<int> CustomerAsync(string code)
    {
        var customer = new Customer { Code = code, Name = $"税区分の会社{code}", ClosingDayValues = [10, 20] };
        await DbAsync(async db =>
        {
            db.Add(customer);
            return await db.SaveChangesAsync();
        });
        return customer.Id;
    }

    /// <summary>標準税率の商品（1,000円）の行に、品名を入力した3区分（輸出免税・不課税・非課税）の行を足した直接売上を登録する。</summary>
    private async Task<int> SaleWithAllCategoriesAsync(int customerId)
    {
        var productId = await DbAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());
        var normal = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == LineBehavior.Normal).Select(c => c.Id).FirstAsync());
        var misc = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == LineBehavior.Misc).Select(c => c.Id).FirstAsync());
        SalesOrderLineInput Free(string name, decimal price, TaxCategory category)
            => new() { LineCategoryId = misc, ProductName = name, Unit = "式", Quantity = 1, UnitPrice = price, TaxCategory = category };

        return await WithAsync(sp => sp.GetRequiredService<DirectSaleService>().CreateDirectAsync(new DirectSaleInput
        {
            CustomerId = customerId,
            SalesDate = Day,
            Lines =
            [
                new() { LineCategoryId = normal, ProductId = productId, Quantity = 1, UnitPrice = 1_000 },
                Free("輸出品", 2_000, TaxCategory.ExportExempt),
                Free("対象外の手数料", 300, TaxCategory.OutOfScope),
                Free("非課税の保険", 40, TaxCategory.Exempt),
            ],
        }));
    }

    [Fact]
    public async Task 課税でない区分の行は消費税0円で区分ごとに集計し仕訳に仮受消費税を足さない()
    {
        var customerId = await CustomerAsync("T-TC01");

        var slipId = await SaleWithAllCategoriesAsync(customerId);

        var slip = await DbAsync(db => db.SalesSlips.AsNoTracking().Include(s => s.Taxes).Include(s => s.Lines)
            .Include(s => s.JournalEntry!).ThenInclude(j => j.Lines).SingleAsync(s => s.Id == slipId));
        Assert.Equal(
            [TaxCategory.Standard, TaxCategory.ExportExempt, TaxCategory.OutOfScope, TaxCategory.Exempt],
            slip.Taxes.OrderByDescending(t => t.TaxRate).ThenBy(t => t.TaxCategory).Select(t => t.TaxCategory));
        Assert.Equal([1_000m, 2_000m, 300m, 40m], slip.Taxes.OrderByDescending(t => t.TaxRate).ThenBy(t => t.TaxCategory).Select(t => t.AmountExcludingTax));
        Assert.Equal(100m, slip.TaxAmount);
        Assert.Equal(3_340m, slip.AmountExcludingTax);
        Assert.Equal(3_440m, slip.AmountIncludingTax);

        // 仕訳は 売掛金／売上＋仮受消費税（標準税率の分だけ）。税額0の区分で、仮受消費税の行は増えない。
        var lines = slip.JournalEntry!.Lines;
        Assert.Equal(3, lines.Count);
        Assert.Equal(3_440m, lines.Sum(l => l.Debit));
        Assert.Equal(3_440m, lines.Sum(l => l.Credit));
    }

    [Fact]
    public async Task 売上明細一覧とCSVに新しい区分の名前が出る()
    {
        var customerId = await CustomerAsync("T-TC02");
        await SaleWithAllCategoriesAsync(customerId);

        var model = await WithAsync(sp => sp.GetRequiredService<SalesDetailListService>().BuildAsync(
            new SalesDetailListQuery(Day, Day, SalesDetailSort.Date, null, "T-TC02", "T-TC02", null)));
        Assert.Equal(
            ["標準税率", "輸出免税", "不課税", "非課税"],
            model.Entries.Where(e => e.Line is not null).Select(e => e.Line!.TaxCategory));

        var client = await ClientAsync();
        var bytes = await client.GetByteArrayAsync(new Uri("/SalesSlips/Csv?from=2031-04-10&to=2031-04-10", UriKind.Relative));
        var rows = Encoding.UTF8.GetString(bytes).Split("\r\n", StringSplitOptions.RemoveEmptyEntries)
            .Where(r => r.Contains(",T-TC02,", StringComparison.Ordinal)).ToList();
        Assert.Equal(4, rows.Count);
        Assert.Contains(rows, r => r.Contains(",ExportExempt,0", StringComparison.Ordinal));
        Assert.Contains(rows, r => r.Contains(",OutOfScope,0", StringComparison.Ordinal));
        Assert.Contains(rows, r => r.Contains(",Exempt,0", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 納品書と伝票の画面で課税でない区分は金額だけの行になる()
    {
        var customerId = await CustomerAsync("T-TC03");
        var slipId = await SaleWithAllCategoriesAsync(customerId);

        var note = await WithAsync(sp => sp.GetRequiredService<DeliveryNoteService>().BuildAsync(slipId));
        Assert.Equal(
            ["10% 対象", "免税 金額", "対象外 金額", "非課税 金額"], note.Taxes.Select(t => t.AmountLabel));
        Assert.Equal([100m, 0m, 0m, 0m], note.Taxes.Select(t => t.TaxAmount));

        var client = await ClientAsync();
        var html = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri($"/SalesSlips/Details/{slipId}", UriKind.Relative)));
        Assert.Contains("10% 対象", html, StringComparison.Ordinal);
        Assert.Contains("免税 金額", html, StringComparison.Ordinal);
        Assert.Contains("対象外 金額", html, StringComparison.Ordinal);
        Assert.Contains("非課税 金額", html, StringComparison.Ordinal);
        Assert.DoesNotContain("免税 対象", html, StringComparison.Ordinal);

        // 納品書の PDF も作れる。
        var pdf = await client.GetByteArrayAsync(new Uri($"/SalesSlips/DeliveryNote/{slipId}", UriKind.Relative));
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(pdf, 0, 4), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 品名を入力する行の税区分が未定義の値なら登録できない()
    {
        var customerId = await CustomerAsync("T-TC04");
        var misc = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == LineBehavior.Misc).Select(c => c.Id).FirstAsync());

        var error = await Assert.ThrowsAsync<DomainException>(() => WithAsync(sp => sp.GetRequiredService<DirectSaleService>().CreateDirectAsync(
            new DirectSaleInput
            {
                CustomerId = customerId,
                SalesDate = Day,
                Lines = [new() { LineCategoryId = misc, ProductName = "誤り", Unit = "式", Quantity = 1, UnitPrice = 100, TaxCategory = (TaxCategory)7 }],
            })));

        Assert.Contains("1行目：税区分が正しくありません", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 商品の税区分に輸出免税は選べず不課税は選べる()
    {
        var client = await ClientAsync();
        var unitId = await DbAsync(db => db.Units.Where(u => u.Name == "本").Select(u => u.Id).SingleAsync());
        var (form, token) = await client.GetFormAsync("/Products/Create");
        Assert.DoesNotContain("輸出免税", form, StringComparison.Ordinal);
        Assert.Contains("不課税", form, StringComparison.Ordinal);

        Dictionary<string, string> Fields(string code, string category) => new()
        {
            ["Code"] = code, ["Name"] = "税区分の確認", ["UnitId"] = $"{unitId}", ["UnitPrice"] = "100",
            ["TaxCategory"] = category, ["IsActive"] = "true",
        };

        var rejected = await client.PostFormAsync("/Products/Create", token, Fields("T-TCX", "ExportExempt"));
        Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
        Assert.Contains("輸出免税は選べません", WebUtility.HtmlDecode(await rejected.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        Assert.False(await DbAsync(db => db.Products.AnyAsync(p => p.Code == "T-TCX")));

        var accepted = await client.PostFormAsync("/Products/Create", token, Fields("T-TCY", "OutOfScope"));
        Assert.Equal(HttpStatusCode.Redirect, accepted.StatusCode);
        Assert.Equal(TaxCategory.OutOfScope, await DbAsync(db => db.Products.Where(p => p.Code == "T-TCY").Select(p => p.TaxCategory).SingleAsync()));
    }

    [Theory]
    [InlineData(TaxCategory.ExportExempt, false)]
    [InlineData((TaxCategory)7, false)]
    [InlineData(TaxCategory.Standard, true)]
    [InlineData(TaxCategory.Reduced, true)]
    [InlineData(TaxCategory.OutOfScope, true)]
    [InlineData(TaxCategory.Exempt, true)]
    public void 商品の入力検査は輸出免税と未定義の値を断る(TaxCategory category, bool valid)
    {
        var input = new ProductInput { TaxCategory = category };
        var results = new List<System.ComponentModel.DataAnnotations.ValidationResult>();

        var ok = System.ComponentModel.DataAnnotations.Validator.TryValidateProperty(
            category, new(input) { MemberName = nameof(ProductInput.TaxCategory) }, results);

        Assert.Equal(valid, ok);
        Assert.Equal(valid ? 0 : 1, results.Count);
    }

    [Fact]
    public async Task 商品のサービスも輸出免税を断る()
    {
        var unitId = await DbAsync(db => db.Units.Where(u => u.Name == "本").Select(u => u.Id).SingleAsync());

        var error = await Assert.ThrowsAsync<DomainException>(() => WithAsync(sp => sp.GetRequiredService<ProductService>().CreateAsync(
            new ProductInput { Code = "T-TCZ", Name = "サービスの確認", UnitId = unitId, UnitPrice = 100, TaxCategory = TaxCategory.ExportExempt })));

        Assert.Contains("輸出免税は選べません", error.Message, StringComparison.Ordinal);
        Assert.False(await DbAsync(db => db.Products.AnyAsync(p => p.Code == "T-TCZ")));
    }

    [Fact]
    public async Task 売上の入力画面の税区分は5つ入金の画面も5つ選べる()
    {
        var client = await ClientAsync("admin@demo.local");

        foreach (var url in new[] { "/SalesSlips/Direct", "/Receipts/Create" })
        {
            var html = await client.GetStringAsync(new Uri(url, UriKind.Relative));
            foreach (var name in new[] { "標準税率", "軽減税率", "輸出免税", "不課税", "非課税" })
            {
                Assert.Contains(name, html, StringComparison.Ordinal);
            }
        }
    }
}
