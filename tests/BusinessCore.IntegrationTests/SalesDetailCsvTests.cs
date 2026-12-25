using System.Net;
using System.Text;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Masters;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>売上明細 CSV（連携ツールに渡すデータ）の確認。</summary>
public class SalesDetailCsvTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private const string ExpectedHeader =
        "伝票番号,行番号,売上日,得意先コード,得意先名,商品コード,商品名,数量,単位,単価,金額（税抜）,税区分,税率,消費税調整額,赤伝,単価の基準,基準の金額,元伝票番号";

    private async Task<int> SaleAsync(string customerCode, DateOnly date, decimal quantity, decimal price)
    {
        var customer = new Customer { Code = customerCode, Name = $"CSVの会社{customerCode}", ClosingDayValues = [10, 20] };
        await DbAsync(async db =>
        {
            db.Add(customer);
            return await db.SaveChangesAsync();
        });
        var productId = await DbAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());
        var categoryId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == LineBehavior.Normal).Select(c => c.Id).FirstAsync());
        return await WithAsync(sp => sp.GetRequiredService<DirectSaleService>().CreateDirectAsync(new DirectSaleInput
        {
            CustomerId = customer.Id,
            SalesDate = date,
            Lines = [new() { LineCategoryId = categoryId, ProductId = productId, Quantity = quantity, UnitPrice = price }],
        }));
    }

    private async Task<HttpClient> ClientAsync()
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("sales@demo.local");
        return client;
    }

    private static async Task<string[]> RowsAsync(HttpClient client, string query)
    {
        var bytes = await client.GetByteArrayAsync(new Uri($"/SalesSlips/Csv?{query}", UriKind.Relative));
        return Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
    }

    [Fact]
    public async Task 売上日の期間の明細を1行ずつ出し期間外は出さない()
    {
        await SaleAsync("T-SD01", new(2027, 5, 10), 3, 500);
        await SaleAsync("T-SD02", new(2027, 6, 10), 1, 900);
        var client = await ClientAsync();

        var rows = await RowsAsync(client, "from=2027-05-01&to=2027-05-31");

        Assert.Equal(ExpectedHeader, rows[0]);
        var mine = Assert.Single(rows[1..], r => r.Contains(",T-SD01,", StringComparison.Ordinal));
        Assert.Contains(",2027-05-10,T-SD01,CSVの会社T-SD01,P-2003,", mine, StringComparison.Ordinal);
        Assert.Contains(",3,", mine, StringComparison.Ordinal);
        Assert.Contains(",500,1500,Standard,0.1,0,0,税抜,1500", mine, StringComparison.Ordinal);
        Assert.DoesNotContain(rows, r => r.Contains("T-SD02", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 赤伝の明細はマイナスで出て元の明細と合計すると0になる()
    {
        var id = await SaleAsync("T-SD03", new(2027, 5, 12), 2, 400);
        var rowVersion = await DbAsync(db => db.SalesSlips.Where(s => s.Id == id).Select(s => s.RowVersion).SingleAsync());
        var originalNumber = await DbAsync(db => db.SalesSlips.Where(s => s.Id == id).Select(s => s.SlipNumber).SingleAsync());
        await WithAsync(sp => sp.GetRequiredService<SalesSlipService>()
            .ReverseAsync(id, new(2027, 5, 13), Convert.ToBase64String(rowVersion)));
        var client = await ClientAsync();

        var rows = (await RowsAsync(client, "from=2027-05-01&to=2027-05-31")).Where(r => r.Contains(",T-SD03,", StringComparison.Ordinal)).ToList();

        Assert.Equal(2, rows.Count);
        var original = Assert.Single(rows, r => r.EndsWith(",0,税抜,800,", StringComparison.Ordinal));
        var red = Assert.Single(rows, r => r.EndsWith($",1,税抜,-800,{originalNumber}", StringComparison.Ordinal));
        Assert.Contains(",2,", original, StringComparison.Ordinal);
        Assert.Contains(",-2,", red, StringComparison.Ordinal);
        Assert.Contains(",400,-800,Standard,", red, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 元伝票番号は_赤伝なら取り消した伝票_調整なら行に指定した伝票で_期間の外の元伝票も出す()
    {
        // 元の伝票は4月、赤伝は5月（期間の外の元伝票も、番号が出る）。
        var april = await SaleAsync("T-SD04", new(2027, 4, 10), 1, 700);
        var aprilNumber = await DbAsync(db => db.SalesSlips.Where(s => s.Id == april).Select(s => s.SlipNumber).SingleAsync());
        var rowVersion = await DbAsync(db => db.SalesSlips.Where(s => s.Id == april).Select(s => s.RowVersion).SingleAsync());
        await WithAsync(sp => sp.GetRequiredService<SalesSlipService>()
            .ReverseAsync(april, new(2027, 5, 14), Convert.ToBase64String(rowVersion)));

        // 金額調整の行は、行に指定した元の伝票の番号が出る。
        var sale = await SaleAsync("T-SD05", new(2027, 5, 10), 1, 900);
        var saleNumber = await DbAsync(db => db.SalesSlips.Where(s => s.Id == sale).Select(s => s.SlipNumber).SingleAsync());
        var customerId = await DbAsync(db => db.Customers.Where(c => c.Code == "T-SD05").Select(c => c.Id).SingleAsync());
        var adjustCategory = await DbAsync(db => db.LineCategories.Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == LineBehavior.AmountAdjust).Select(c => c.Id).FirstAsync());
        await WithAsync(sp => sp.GetRequiredService<DirectSaleService>().CreateDirectAsync(new DirectSaleInput
        {
            CustomerId = customerId,
            SalesDate = new(2027, 5, 11),
            Lines = [new() { LineCategoryId = adjustCategory, Amount = -50, RelatedSlipNumber = saleNumber, ProductName = "調整" }],
        }));
        var client = await ClientAsync();

        var rows = await RowsAsync(client, "from=2027-05-01&to=2027-05-31");

        var red = Assert.Single(rows, r => r.Contains(",T-SD04,", StringComparison.Ordinal));
        Assert.EndsWith($",1,税抜,-700,{aprilNumber}", red, StringComparison.Ordinal);
        var adjustment = Assert.Single(rows, r => r.Contains(",T-SD05,", StringComparison.Ordinal) && r.Contains(",調整,", StringComparison.Ordinal));
        Assert.EndsWith($",{saleNumber}", adjustment, StringComparison.Ordinal);
        var normal = Assert.Single(rows, r => r.Contains(",T-SD05,", StringComparison.Ordinal) && r.EndsWith(",税抜,900,", StringComparison.Ordinal));
        Assert.NotEmpty(normal);
    }

    [Fact]
    public async Task 期間が正しくないときはエラーを出して一覧に戻る()
    {
        var client = await ClientAsync();

        foreach (var query in new[] { "from=2027-06-01&to=2027-05-01", "from=2027-06-01", string.Empty })
        {
            var response = await client.GetAsync(new Uri($"/SalesSlips/Csv?{query}", UriKind.Relative));
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Equal("/SalesSlips", response.Headers.Location?.OriginalString);
        }
    }
}
