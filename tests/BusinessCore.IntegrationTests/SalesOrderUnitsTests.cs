using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using BusinessCore.Domain.Sales;
using BusinessCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

public class SalesOrderUnitsTests(BusinessCoreWebFactory factory) : IClassFixture<BusinessCoreWebFactory>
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

    /// <summary>緑茶（箱が基準単位。ケース＝12箱、14,400円）の1行の受注。</summary>
    private async Task<Dictionary<string, string>> OrderFormAsync(string? unit, string? conversion, string quantity = "2", string price = "14400")
    {
        var customerId = await QueryAsync(db => db.Customers.Where(c => c.Code == "C0002").Select(c => c.Id).SingleAsync());
        var tea = await QueryAsync(db => db.Products.Where(p => p.Code == "P-1002").Select(p => p.Id).SingleAsync());
        var form = new Dictionary<string, string>
        {
            ["CustomerId"] = $"{customerId}",
            ["OrderDate"] = "2027-01-20",
            ["Lines[0].ProductId"] = $"{tea}",
            ["Lines[0].Quantity"] = quantity,
            ["Lines[0].UnitPrice"] = price,
        };
        if (unit is not null)
        {
            form["Lines[0].ProductUnit"] = unit;
        }

        if (conversion is not null)
        {
            form["Lines[0].ConversionQuantity"] = conversion;
        }

        return form;
    }

    private async Task<HttpResponseMessage> PostOrderAsync(HttpClient client, Dictionary<string, string> form)
    {
        var (_, token) = await client.GetFormAsync("/SalesOrders/Create");
        return await client.PostFormAsync("/SalesOrders/Create", token, form);
    }

    private static int IdFrom(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!.ToString();
        return int.Parse(location[(location.LastIndexOf('/') + 1)..]);
    }

    [Fact]
    public async Task 商品の検索結果に販売単位の一覧が付く()
    {
        var client = await ClientAsync();

        var json = await client.GetStringAsync(new Uri("/Lookup/ByCode?type=Product&code=P-1002", UriKind.Relative));
        using var document = JsonDocument.Parse(json);
        var units = document.RootElement.GetProperty("units");

        Assert.Equal(2, units.GetArrayLength());
        Assert.Equal(("箱", 1m, 1280m), (units[0].GetProperty("name").GetString(), units[0].GetProperty("conversionQuantity").GetDecimal(), units[0].GetProperty("unitPrice").GetDecimal()));
        // ケースは登録した単価、ペーパーフィルターのケースは基準単価×換算数量。
        Assert.Equal(("ケース", 12m, 14400m), (units[1].GetProperty("name").GetString(), units[1].GetProperty("conversionQuantity").GetDecimal(), units[1].GetProperty("unitPrice").GetDecimal()));
        using var filter = JsonDocument.Parse(await client.GetStringAsync(new Uri("/Lookup/ByCode?type=Product&code=P-2003", UriKind.Relative)));
        Assert.Equal(1050m, filter.RootElement.GetProperty("units")[1].GetProperty("unitPrice").GetDecimal());
    }

    [Fact]
    public async Task ケースで受注すると受注残は基準単位で持つ()
    {
        var client = await ClientAsync();

        var id = IdFrom(await PostOrderAsync(client, await OrderFormAsync("ケース", "12")));

        var line = (await QueryAsync(db => db.SalesOrders.AsNoTracking().Include(o => o.Lines).SingleAsync(o => o.Id == id))).Lines[0];
        Assert.Equal(("ケース", "箱", 12m), (line.Unit, line.BaseUnit, line.ConversionQuantity));
        Assert.Equal((2m, 24m, 24m, 28_800m), (line.Quantity, line.BaseQuantity, line.RemainingQuantity, line.Amount));
        var details = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri($"/SalesOrders/Details/{id}", UriKind.Relative)));
        Assert.Contains(">2ケース</span>", details, StringComparison.Ordinal);
        Assert.Contains("data-base=\"24\"", details, StringComparison.Ordinal);

        // 変更の画面には選んだ単位と換算数量が入る。
        var edit = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri($"/SalesOrders/Edit/{id}", UriKind.Relative)));
        Assert.Matches("<option value=\"ケース\"[^>]*selected", edit);
    }

    [Fact]
    public async Task 換算数量は明細で変更できる()
    {
        var client = await ClientAsync();

        var id = IdFrom(await PostOrderAsync(client, await OrderFormAsync("ケース", "10", price: "12000")));

        var line = (await QueryAsync(db => db.SalesOrders.AsNoTracking().Include(o => o.Lines).SingleAsync(o => o.Id == id))).Lines[0];
        Assert.Equal((10m, 20m), (line.ConversionQuantity, line.BaseQuantity));
    }

    [Fact]
    public async Task 単位を指定しなければ基準単位で換算数量は1()
    {
        var client = await ClientAsync();

        var id = IdFrom(await PostOrderAsync(client, await OrderFormAsync(null, null, price: "1280")));

        var line = (await QueryAsync(db => db.SalesOrders.AsNoTracking().Include(o => o.Lines).SingleAsync(o => o.Id == id))).Lines[0];
        Assert.Equal(("箱", "箱", 1m), (line.Unit, line.BaseUnit, line.ConversionQuantity));
    }

    [Fact]
    public async Task 登録されていない単位や基準単位の換算数量の変更は受け付けない()
    {
        var client = await ClientAsync();

        var unknown = await PostOrderAsync(client, await OrderFormAsync("ボール", "6"));
        Assert.Equal(HttpStatusCode.OK, unknown.StatusCode);
        Assert.Contains("「ボール」は、この商品に登録されていません。", WebUtility.HtmlDecode(await unknown.Content.ReadAsStringAsync()), StringComparison.Ordinal);

        var baseUnit = await PostOrderAsync(client, await OrderFormAsync("箱", "12"));
        Assert.Contains("基準単位の換算数量は1です。", WebUtility.HtmlDecode(await baseUnit.Content.ReadAsStringAsync()), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ケースの受注を端数のケースで出荷しても残りは基準単位で正確()
    {
        var client = await ClientAsync();
        var id = IdFrom(await PostOrderAsync(client, await OrderFormAsync("ケース", "12")));
        var order = await QueryAsync(db => db.SalesOrders.AsNoTracking().SingleAsync(o => o.Id == id));

        // 0.25ケース（3箱）を出荷する。
        var (html, token) = await client.GetFormAsync($"/SalesSlips/Create?orderId={id}");
        var response = await client.PostFormAsync("/SalesSlips/Create", token, new Dictionary<string, string>
        {
            ["OrderId"] = $"{id}",
            ["ShipmentDate"] = "2027-01-25",
            ["OrderRowVersion"] = WebClientExtensions.RowVersionOf(html.Replace("name=\"OrderRowVersion\"", "name=\"RowVersion\"", StringComparison.Ordinal)),
            ["Lines[0].OrderLineNo"] = "1",
            ["Lines[0].Quantity"] = "0.25",
        });
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        var line = (await QueryAsync(db => db.SalesOrders.AsNoTracking().Include(o => o.Lines).SingleAsync(o => o.Id == order.Id))).Lines[0];
        Assert.Equal((3m, 21m), (line.ShippedQuantity, line.RemainingQuantity));
        var status = await QueryAsync(db => db.SalesOrders.Where(o => o.Id == id).Select(o => o.Status).SingleAsync());
        Assert.Equal(SalesOrderStatus.PartiallyShipped, status);
    }
    private async Task<HttpResponseMessage> ShipAsync(HttpClient client, int orderId, string quantity, string? unit)
    {
        var (html, token) = await client.GetFormAsync($"/SalesSlips/Create?orderId={orderId}");
        var fields = new Dictionary<string, string>
        {
            ["OrderId"] = $"{orderId}",
            ["ShipmentDate"] = "2027-01-25",
            ["OrderRowVersion"] = WebClientExtensions.RowVersionOf(html.Replace("name=\"OrderRowVersion\"", "name=\"RowVersion\"", StringComparison.Ordinal)),
            ["Lines[0].OrderLineNo"] = "1",
            ["Lines[0].Quantity"] = quantity,
        };
        if (unit is not null)
        {
            fields["Lines[0].Unit"] = unit;
        }

        return await client.PostFormAsync("/SalesSlips/Create", token, fields);
    }

    [Fact]
    public async Task ケースの受注を基準単位のバラで出荷し受注残と金額が正しくなる()
    {
        var client = await ClientAsync();
        var id = IdFrom(await PostOrderAsync(client, await OrderFormAsync("ケース", "12")));

        // 2ケース（24箱）の受注から、10箱を出荷する。単価は受注の14,400円/ケースから換算して1,200円。
        var slipId = IdFrom(await ShipAsync(client, id, "10", "箱"));

        var slipLine = (await QueryAsync(db => db.SalesSlips.AsNoTracking().Include(s => s.Lines).SingleAsync(s => s.Id == slipId))).Lines[0];
        Assert.Equal(("箱", 1m, 10m, 1_200m, 12_000m), (slipLine.Unit, slipLine.ConversionQuantity, slipLine.BaseQuantity, slipLine.UnitPrice, slipLine.Amount));
        var line = (await QueryAsync(db => db.SalesOrders.AsNoTracking().Include(o => o.Lines).SingleAsync(o => o.Id == id))).Lines[0];
        Assert.Equal((10m, 14m), (line.ShippedQuantity, line.RemainingQuantity));

        // 残りは「1ケース2箱」と表示し、基準単位なら「14箱」。
        var details = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri($"/SalesOrders/Details/{id}", UriKind.Relative)));
        Assert.Contains(">1ケース2箱</span>", details, StringComparison.Ordinal);
        Assert.Contains("data-base=\"14\"", details, StringComparison.Ordinal);
        Assert.Contains("qtyBaseToggle", details, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 出荷の画面は受注残を端数なく表せる単位を初期値にする()
    {
        var client = await ClientAsync();
        var id = IdFrom(await PostOrderAsync(client, await OrderFormAsync("ケース", "12")));
        IdFrom(await ShipAsync(client, id, "10", "箱"));

        // 残り14箱は 1.1666…ケースなので、基準単位（箱）で出荷する初期値になる。
        var html = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri($"/SalesSlips/Create?orderId={id}", UriKind.Relative)));

        Assert.Contains("name=\"Lines[0].Quantity\" value=\"14\"", html, StringComparison.Ordinal);
        Assert.Matches("<option value=\"箱\"[^>]*selected", html);
    }

    [Fact]
    public async Task 出荷で選べない単位や受注残を超える数量は受け付けない()
    {
        var client = await ClientAsync();
        var id = IdFrom(await PostOrderAsync(client, await OrderFormAsync("ケース", "12")));

        var unknown = await ShipAsync(client, id, "1", "ボール");
        Assert.Equal(HttpStatusCode.OK, unknown.StatusCode);
        Assert.Contains("単位「ボール」では出荷できません。", WebUtility.HtmlDecode(await unknown.Content.ReadAsStringAsync()), StringComparison.Ordinal);

        var tooMany = await ShipAsync(client, id, "25", "箱");
        Assert.Contains("受注残（24箱）", WebUtility.HtmlDecode(await tooMany.Content.ReadAsStringAsync()), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 割り切れない単価の受注を基準単位で全量出荷しても受注の金額になる()
    {
        var client = await ClientAsync();
        // ペーパーフィルター（基準：箱）を、3箱入りのケース 1,000円 で 1ケース受注する。
        var customerId = await QueryAsync(db => db.Customers.Where(c => c.Code == "C0002").Select(c => c.Id).SingleAsync());
        var productId = await QueryAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());
        var (_, token) = await client.GetFormAsync("/SalesOrders/Create");
        var id = IdFrom(await client.PostFormAsync("/SalesOrders/Create", token, new Dictionary<string, string>
        {
            ["CustomerId"] = $"{customerId}",
            ["OrderDate"] = "2027-01-20",
            ["Lines[0].ProductId"] = $"{productId}",
            ["Lines[0].ProductUnit"] = "ケース",
            ["Lines[0].ConversionQuantity"] = "3",
            ["Lines[0].Quantity"] = "1",
            ["Lines[0].UnitPrice"] = "1000",
        }));

        var slipId = IdFrom(await ShipAsync(client, id, "3", "箱"));

        var slip = await QueryAsync(db => db.SalesSlips.AsNoTracking().SingleAsync(s => s.Id == slipId));
        Assert.Equal(1_000m, slip.AmountExcludingTax);

        // 訂正の画面を何も変えずに送ると、変更なしになる（金額が 999円 に変わらない）。
        var (html, correctToken) = await client.GetFormAsync($"/SalesSlips/Correct/{slipId}");
        var unchanged = await client.PostFormAsync($"/SalesSlips/Correct/{slipId}", correctToken, UnchangedCorrection(html));
        Assert.Contains("変更がありません。", WebUtility.HtmlDecode(await unchanged.Content.ReadAsStringAsync()), StringComparison.Ordinal);
    }

    /// <summary>訂正の画面の初期値を、そのまま送る内容。</summary>
    private static Dictionary<string, string> UnchangedCorrection(string html)
    {
        var fields = new Dictionary<string, string>();
        foreach (Match input in Regex.Matches(html, "<input[^>]*>"))
        {
            var name = Regex.Match(input.Value, " name=\"((?:RowVersion|Lines)[^\"]*)\"").Groups[1].Value;
            if (name.Length > 0)
            {
                fields[name] = WebUtility.HtmlDecode(Regex.Match(input.Value, " value=\"([^\"]*)\"").Groups[1].Value);
            }
        }

        return fields;
    }

    [Fact]
    public async Task 端数の数量で出荷した売上伝票も赤伝で受注残に正確に戻る()
    {
        var client = await ClientAsync();
        var id = IdFrom(await PostOrderAsync(client, await OrderFormAsync("ケース", "12", quantity: "1", price: "12000")));

        // 12箱のうち、11.99箱を出荷してから、残りの 0.01箱 を出荷する。
        IdFrom(await ShipAsync(client, id, "11.99", "箱"));
        var slipId = IdFrom(await ShipAsync(client, id, "0.01", "箱"));
        var line = (await QueryAsync(db => db.SalesOrders.AsNoTracking().Include(o => o.Lines).SingleAsync(o => o.Id == id))).Lines[0];
        Assert.Equal((12m, 0m), (line.ShippedQuantity, line.RemainingQuantity));

        var (html, token) = await client.GetFormAsync($"/SalesSlips/Details/{slipId}");
        var cancel = await client.PostFormAsync($"/SalesSlips/Reverse/{slipId}", token, new Dictionary<string, string>
        {
            ["date"] = "2027-01-25",
            ["rowVersion"] = WebUtility.HtmlDecode(Regex.Match(html, "name=\"rowVersion\" value=\"([^\"]+)\"").Groups[1].Value),
        });

        Assert.Equal(HttpStatusCode.Redirect, cancel.StatusCode);
        var after = (await QueryAsync(db => db.SalesOrders.AsNoTracking().Include(o => o.Lines).SingleAsync(o => o.Id == id))).Lines[0];
        Assert.Equal((11.99m, 0.01m), (after.ShippedQuantity, after.RemainingQuantity));
    }
}
