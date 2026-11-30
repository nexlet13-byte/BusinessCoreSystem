using System.Net;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Tax;
using BusinessCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

public class TradeSettingsTests(BusinessCoreWebFactory factory) : IClassFixture<BusinessCoreWebFactory>
{
    private async Task<T> QueryAsync<T>(Func<BusinessCoreDbContext, Task<T>> query)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>());
    }

    private async Task<HttpClient> ClientAsync()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("sales@demo.local");
        return client;
    }

    /// <summary>指定した税設定の得意先を作り、105円の明細3行の受注フォームを返す。</summary>
    private async Task<Dictionary<string, string>> FormAsync(
        string code, TaxCalculationUnit? unit, RoundingMode? rounding = null)
    {
        var customerId = await QueryAsync(async db =>
        {
            var customer = new Domain.Masters.Customer
            {
                Code = code, Name = code, TaxCalculationUnit = unit, TaxRounding = rounding,
            };
            db.Customers.Add(customer);
            await db.SaveChangesAsync();
            return customer.Id;
        });
        var filter = await QueryAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());

        var form = new Dictionary<string, string> { ["CustomerId"] = $"{customerId}", ["OrderDate"] = "2027-01-20" };
        for (var i = 0; i < 3; i++)
        {
            form[$"Lines[{i}].ProductId"] = $"{filter}";
            form[$"Lines[{i}].Quantity"] = "1";
            form[$"Lines[{i}].UnitPrice"] = "105";
        }

        return form;
    }

    private static async Task<(HttpStatusCode Status, string Body)> PostAsync(HttpClient client, string url, Dictionary<string, string> form)
    {
        var (_, token) = await client.GetFormAsync("/SalesOrders/Create");
        var response = await client.PostFormAsync(url, token, form);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("U-INV", null, null, "346")]                                           // 指定なし＝会社（請求・切捨）315+31
    [InlineData("U-LINE", TaxCalculationUnit.Line, null, "345")]                       // 10円×3
    [InlineData("U-UP", TaxCalculationUnit.Invoice, RoundingMode.Ceiling, "347")]      // 31.5→32
    public async Task 得意先の設定で消費税が変わる(string code, TaxCalculationUnit? unit, RoundingMode? rounding, string total)
    {
        var client = await ClientAsync();

        var (_, html) = await PostAsync(client, "/SalesOrders/PreviewTotals", await FormAsync(code, unit, rounding));

        Assert.Contains($"data-total=\"including\">{total} 円", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 受注の金額は後でマスタを変えても変わらない()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("sales@demo.local");
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>();
        var customer = new Customer { Code = "T-SNAP", Name = "固定の確認", TaxRounding = RoundingMode.Floor };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        var product = await db.Products.SingleAsync(p => p.Code == "P-2003");

        // 105円 → 消費税 10.5円（切り捨てで10円、税込115円）
        var form = new Dictionary<string, string>
        {
            ["CustomerId"] = $"{customer.Id}",
            ["OrderDate"] = "2027-01-20",
            ["Lines[0].ProductId"] = $"{product.Id}",
            ["Lines[0].Quantity"] = "1",
            ["Lines[0].UnitPrice"] = "105",
        };
        var (_, token) = await client.GetFormAsync("/SalesOrders/Create");
        var created = await client.PostFormAsync("/SalesOrders/Create", token, form);
        var location = created.Headers.Location!.ToString();
        var id = int.Parse(location[(location.LastIndexOf('/') + 1)..]);

        customer.TaxRounding = RoundingMode.Ceiling;
        await db.SaveChangesAsync();

        Assert.Contains("data-total=\"including\">115 円<", await client.GetStringAsync($"/SalesOrders/Details/{id}"), StringComparison.Ordinal);

        // 変更画面のプレビューも、受注した時点の設定を使う。新規の受注には新しい設定を使う。
        var preview = new Dictionary<string, string>(form) { ["OrderId"] = $"{id}" };
        Assert.Contains(
            "data-total=\"including\">115 円<",
            await (await client.PostFormAsync("/SalesOrders/PreviewTotals", token, preview)).Content.ReadAsStringAsync(),
            StringComparison.Ordinal);
        Assert.Contains(
            "data-total=\"including\">116 円<",
            await (await client.PostFormAsync("/SalesOrders/PreviewTotals", token, form)).Content.ReadAsStringAsync(),
            StringComparison.Ordinal);

        // 更新しても、得意先を変えなければ設定は変わらない。
        var (html, editToken) = await client.GetFormAsync($"/SalesOrders/Edit/{id}");
        form["RowVersion"] = WebClientExtensions.RowVersionOf(html);
        form["Lines[0].Quantity"] = "3";
        Assert.Equal(HttpStatusCode.Redirect, (await client.PostFormAsync($"/SalesOrders/Edit/{id}", editToken, form)).StatusCode);
        var saved = await db.SalesOrders.AsNoTracking().SingleAsync(o => o.Id == id);
        Assert.Equal(RoundingMode.Floor, saved.TaxRounding);
    }

    [Fact]
    public async Task 請求先がある得意先の受注は請求先の設定で計算する()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("sales@demo.local");
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>();
        var billing = new Customer { Code = "T-HQ", Name = "本社", TaxCalculationUnit = TaxCalculationUnit.Line };
        db.Customers.Add(billing);
        await db.SaveChangesAsync();
        var branch = new Customer { Code = "T-SHOP", Name = "店舗", BillingCustomerId = billing.Id };
        db.Customers.Add(branch);
        await db.SaveChangesAsync();
        var productId = await db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync();

        var (_, token) = await client.GetFormAsync("/SalesOrders/Create");
        var response = await client.PostFormAsync("/SalesOrders/PreviewTotals", token, new Dictionary<string, string>
        {
            ["CustomerId"] = $"{branch.Id}",
            ["OrderDate"] = "2027-01-20",
            ["Lines[0].ProductId"] = $"{productId}",
            ["Lines[0].Quantity"] = "1",
            ["Lines[0].UnitPrice"] = "105",
            ["Lines[1].ProductId"] = $"{productId}",
            ["Lines[1].Quantity"] = "1",
            ["Lines[1].UnitPrice"] = "105",
        });

        // 明細単位（請求先の設定）なら 10 + 10 = 20 円。請求単位なら 21 円。
        Assert.Contains("data-total=\"including\">230 円<", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 伝票単位の得意先は消費税を手入力して保存できる()
    {
        var client = await ClientAsync();
        var form = await FormAsync("U-SLIP", TaxCalculationUnit.Slip);
        form["TaxAdjustments[0].TaxCategory"] = "Standard";
        form["TaxAdjustments[0].TaxAmount"] = "32";

        var (status, _) = await PostAsync(client, "/SalesOrders/Create", form);

        Assert.Equal(HttpStatusCode.Redirect, status);
        Assert.Equal(32m, await QueryAsync(db => db.SalesOrders.SelectMany(o => o.TaxAdjustments).Select(a => a.TaxAmount).SingleAsync()));
        var id = await QueryAsync(db => db.SalesOrders.Where(o => o.TaxAdjustments.Count > 0).Select(o => o.Id).SingleAsync());
        var details = await client.GetStringAsync(new Uri($"/SalesOrders/Details/{id}", UriKind.Relative));
        Assert.Contains("data-total=\"including\">347 円", details, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 差が大きすぎる消費税は登録できない()
    {
        var client = await ClientAsync();
        var form = await FormAsync("U-SLIP2", TaxCalculationUnit.Slip);
        form["TaxAdjustments[0].TaxCategory"] = "Standard";
        form["TaxAdjustments[0].TaxAmount"] = "100";

        var (status, html) = await PostAsync(client, "/SalesOrders/Create", form);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("差を3円以内にしてください。", html, StringComparison.Ordinal);
    }
}
