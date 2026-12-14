using System.Net;
using System.Text.RegularExpressions;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Tax;
using BusinessCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>取引の途中で得意先や納入先を無効にしても、出荷・請求・入金を最後まで処理できることの確認。</summary>
public class InactiveMasterBillingTests(BusinessCoreWebFactory factory) : IClassFixture<BusinessCoreWebFactory>
{
    private async Task<HttpClient> ClientAsync()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("admin@demo.local");
        return client;
    }

    private async Task<T> DbAsync<T>(Func<BusinessCoreDbContext, Task<T>> query)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>());
    }

    private static int IdFrom(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!.ToString();
        return int.Parse(location[(location.LastIndexOf('/') + 1)..]);
    }

    private async Task<T> AddAsync<T>(T entity)
        where T : class
    {
        await DbAsync(async db =>
        {
            db.Add(entity);
            return await db.SaveChangesAsync();
        });
        return entity;
    }

    /// <summary>105円（10%）を1個受注して、受注の Id を返す。</summary>
    private async Task<int> OrderAsync(HttpClient client, Customer customer, string date, DeliveryDestination? destination = null)
    {
        var productId = await DbAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());
        var (_, token) = await client.GetFormAsync("/SalesOrders/Create");
        var fields = new Dictionary<string, string>
        {
            ["CustomerId"] = $"{customer.Id}",
            ["OrderDate"] = date,
            ["Lines[0].ProductId"] = $"{productId}",
            ["Lines[0].Quantity"] = "1",
            ["Lines[0].UnitPrice"] = "105",
        };
        if (destination is not null)
        {
            fields["DeliveryDestinationId"] = $"{destination.Id}";
            fields["DeliveryName"] = destination.Name;
        }

        return IdFrom(await client.PostFormAsync("/SalesOrders/Create", token, fields));
    }

    /// <summary>受注を全部出荷して、伝票の Id を返す。</summary>
    private static async Task<int> ShipAsync(HttpClient client, int orderId, string date)
    {
        var (html, token) = await client.GetFormAsync($"/SalesSlips/Create?orderId={orderId}");
        var rowVersion = WebUtility.HtmlDecode(Regex.Match(html, "name=\"OrderRowVersion\" value=\"([^\"]+)\"").Groups[1].Value);
        return IdFrom(await client.PostFormAsync("/SalesSlips/Create", token, new Dictionary<string, string>
        {
            ["OrderId"] = $"{orderId}",
            ["ShipmentDate"] = date,
            ["OrderRowVersion"] = rowVersion,
            ["Lines[0].OrderLineNo"] = "1",
            ["Lines[0].Quantity"] = "1",
        }));
    }

    private static async Task CloseAsync(HttpClient client, string date, int customerId)
    {
        var (_, token) = await client.GetFormAsync("/Receipts/Create");
        await client.PostFormAsync("/Invoices/Close", token, new Dictionary<string, string>
        {
            ["closingDate"] = date,
            ["customerIds"] = $"{customerId}",
        });
    }

    /// <summary>無効な得意先を含めて、コードで確定する。outstanding は入金・締めの画面の指定。</summary>
    private static async Task<HttpStatusCode> LookupAsync(HttpClient client, string code, string? outstanding)
    {
        var url = $"/Lookup/ByCode?type=Customer&code={code}&includeInactive=true&outstanding={outstanding}";
        return (await client.GetAsync(new Uri(url, UriKind.Relative))).StatusCode;
    }

    [Fact]
    public async Task 検収前の伝票だけの無効な得意先は締めの候補に出さず入金の候補には出す()
    {
        var client = await ClientAsync();
        var customer = await AddAsync(new Customer
        {
            Code = "T-OFFA", Name = "検収の会社", ClosingDayValues = [20],
            RevenueRecognitionBasis = RevenueRecognitionBasis.Acceptance,
        });
        var orderId = await OrderAsync(client, customer, "2027-01-05");
        await ShipAsync(client, orderId, "2027-01-06");
        await DbAsync(db => db.Customers.Where(c => c.Id == customer.Id)
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.IsActive, false)));

        Assert.Equal(HttpStatusCode.NotFound, await LookupAsync(client, "T-OFFA", "closing"));
        Assert.Equal(HttpStatusCode.OK, await LookupAsync(client, "T-OFFA", "receipt"));
    }

    [Fact]
    public async Task 無効にした商品は返品の行にだけ選べる()
    {
        var client = await ClientAsync();
        var customer = await AddAsync(new Customer { Code = "T-RETP", Name = "返品する会社", ClosingDayValues = [20] });
        var sold = await DbAsync(db => db.Products.AsNoTracking().SingleAsync(p => p.Code == "P-2003"));
        var product = await AddAsync(new Product
        {
            Code = "T-END", Name = "販売をやめた商品", UnitId = sold.UnitId, UnitPrice = 100, TaxCategory = TaxCategory.Standard, IsActive = false,
        });

        async Task<HttpResponseMessage> DirectAsync(LineBehavior behavior)
        {
            var category = await DbAsync(db => db.LineCategories
                .Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == behavior).Select(c => c.Id).FirstAsync());
            var (_, token) = await client.GetFormAsync("/SalesSlips/Direct");
            return await client.PostFormAsync("/SalesSlips/Direct", token, new Dictionary<string, string>
            {
                ["CustomerId"] = $"{customer.Id}",
                ["SalesDate"] = "2027-01-10",
                ["Lines[0].LineCategoryId"] = $"{category}",
                ["Lines[0].ProductId"] = $"{product.Id}",
                ["Lines[0].Quantity"] = "1",
                ["Lines[0].UnitPrice"] = "100",
            });
        }

        var normal = await DirectAsync(LineBehavior.Normal);
        Assert.Equal(HttpStatusCode.OK, normal.StatusCode);
        Assert.Contains("選択した商品は使えません", WebUtility.HtmlDecode(await normal.Content.ReadAsStringAsync()), StringComparison.Ordinal);

        IdFrom(await DirectAsync(LineBehavior.Return));
    }

    [Fact]
    public async Task 無効にした得意先には売上は登録できないが返品と値引きは登録できる()
    {
        var client = await ClientAsync();
        var customer = await AddAsync(new Customer { Code = "T-OFFR", Name = "返品の会社", ClosingDayValues = [20], IsActive = false });
        var productId = await DbAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());

        async Task<HttpResponseMessage> DirectAsync(LineBehavior behavior)
        {
            var category = await DbAsync(db => db.LineCategories
                .Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == behavior).Select(c => c.Id).FirstAsync());
            var (_, token) = await client.GetFormAsync("/SalesSlips/Direct");
            var fields = new Dictionary<string, string>
            {
                ["CustomerId"] = $"{customer.Id}",
                ["SalesDate"] = "2027-01-10",
                ["Lines[0].LineCategoryId"] = $"{category}",
                ["Lines[0].Quantity"] = "1",
                ["Lines[0].UnitPrice"] = "105",
            };
            // 値引きは商品を選ばず、品名を送る（画面では区分名が初期値として入る）。
            if (behavior == LineBehavior.Discount)
            {
                fields["Lines[0].ProductName"] = "値引き";
            }
            else
            {
                fields["Lines[0].ProductId"] = $"{productId}";
            }

            return await client.PostFormAsync("/SalesSlips/Direct", token, fields);
        }

        // 通常の売上は、入力画面に戻ってエラーになる。
        var normal = await DirectAsync(LineBehavior.Normal);
        Assert.Equal(HttpStatusCode.OK, normal.StatusCode);
        Assert.Contains("無効な得意先です", WebUtility.HtmlDecode(await normal.Content.ReadAsStringAsync()), StringComparison.Ordinal);

        IdFrom(await DirectAsync(LineBehavior.Return));
        IdFrom(await DirectAsync(LineBehavior.Discount));

        // 返品と値引きで残高がマイナスになるので、締めの対象になる。
        await CloseAsync(client, "2027-01-20", customer.Id);
        var invoice = await DbAsync(db => db.Invoices.AsNoTracking().SingleAsync(i => i.CustomerId == customer.Id));
        Assert.Equal(-210m, invoice.SalesAmount);
    }

    [Fact]
    public async Task 無効にした得意先でも受注済みの出荷と締めと請求書の発行と入金ができる()
    {
        var client = await ClientAsync();
        var customer = await AddAsync(new Customer { Code = "T-OFFC", Name = "取引をやめる会社", ClosingDayValues = [20] });
        await ShipAsync(client, await OrderAsync(client, customer, "2027-01-05"), "2027-01-10");
        var backorder = await OrderAsync(client, customer, "2027-01-08");

        await DbAsync(db => db.Customers.Where(c => c.Id == customer.Id).ExecuteUpdateAsync(s => s.SetProperty(c => c.IsActive, false)));

        // 無効にする前の受注は出荷でき、締日の一覧にも出る。
        await ShipAsync(client, backorder, "2027-01-15");
        var preview = await client.GetStringAsync("/Invoices/Closing?closingDate=2027-01-20");
        Assert.Contains("data-billed=\"T-OFFC\">231<", preview, StringComparison.Ordinal);
        await CloseAsync(client, "2027-01-20", customer.Id);
        // 残高があるので、入金の画面の候補に出る。
        Assert.Equal(HttpStatusCode.OK, await LookupAsync(client, "T-OFFC", "Receipt"));

        var invoice = await DbAsync(db => db.Invoices.AsNoTracking().SingleAsync(i => i.CustomerId == customer.Id));
        var pdf = await client.GetAsync(new Uri($"/Invoices/Pdf/{invoice.Id}", UriKind.Relative));
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);

        var transfer = await DbAsync(db => db.LineCategories.Where(c => c.SlipKind == SlipKind.Receipt && c.Code == "01").Select(c => c.Id).SingleAsync());
        var (_, token) = await client.GetFormAsync("/Receipts/Create");
        IdFrom(await client.PostFormAsync("/Receipts/Create", token, new Dictionary<string, string>
        {
            ["CustomerId"] = $"{customer.Id}",
            ["ReceiptDate"] = "2027-02-10",
            ["Lines[0].LineCategoryId"] = $"{transfer}",
            ["Lines[0].Amount"] = "231",
        }));
        // 残高が0になると入金の候補から外れる。入金をまだ請求書に載せていないので、締めの候補には出る。
        Assert.Equal(HttpStatusCode.NotFound, await LookupAsync(client, "T-OFFC", "Receipt"));
        Assert.Equal(HttpStatusCode.OK, await LookupAsync(client, "T-OFFC", "Closing"));
        await CloseAsync(client, "2027-02-20", customer.Id);

        // 締め終わると締めの候補からも外れ、1社を指定しても一覧に出ない。過去の伝票を探す画面では選べる。
        Assert.Equal(HttpStatusCode.NotFound, await LookupAsync(client, "T-OFFC", "Closing"));
        Assert.Equal(HttpStatusCode.OK, await LookupAsync(client, "T-OFFC", null));
        var after = await client.GetStringAsync("/Invoices/Closing?closingDate=2027-03-20&customerCodeFrom=T-OFFC&customerCodeTo=T-OFFC");
        Assert.DoesNotContain("name=\"customerIds\"", after, StringComparison.Ordinal);
        var search = await client.GetStringAsync("/Lookup/Search?type=Customer&keyword=T-OFFC&includeInactive=true&outstanding=Closing");
        Assert.DoesNotContain("T-OFFC", search, StringComparison.Ordinal);
        Assert.Equal(0m, await DbAsync(db => db.Invoices.Where(i => i.CustomerId == customer.Id)
            .OrderByDescending(i => i.ClosingDate).Select(i => i.PreviousAmount - i.ReceiptAmount + i.SalesAmount + i.TaxAmount).FirstAsync()));
    }

    [Fact]
    public async Task 無効にした請求先でも支店の売上を締められる()
    {
        var client = await ClientAsync();
        var head = await AddAsync(new Customer { Code = "T-OFFH", Name = "無効にする本社", ClosingDayValues = [20] });
        var branch = await AddAsync(new Customer { Code = "T-OFFB", Name = "支店", BillingCustomerId = head.Id });
        await ShipAsync(client, await OrderAsync(client, branch, "2027-01-05"), "2027-01-10");

        await DbAsync(db => db.Customers.Where(c => c.Id == head.Id).ExecuteUpdateAsync(s => s.SetProperty(c => c.IsActive, false)));
        await CloseAsync(client, "2027-01-20", head.Id);

        var invoice = await DbAsync(db => db.Invoices.AsNoTracking().SingleAsync(i => i.CustomerId == head.Id));
        Assert.Equal(105m, invoice.SalesAmount);
    }

    [Fact]
    public async Task 無効にした納入先の受注も出荷と締めができ納入先の名称は残る()
    {
        var client = await ClientAsync();
        var customer = await AddAsync(new Customer { Code = "T-OFFD", Name = "納入先の確認", ClosingDayValues = [20] });
        var destination = await AddAsync(new DeliveryDestination { CustomerId = customer.Id, Code = "D-OFF", Name = "閉鎖する倉庫" });
        var orderId = await OrderAsync(client, customer, "2027-01-05", destination);

        await DbAsync(db => db.DeliveryDestinations.Where(d => d.Id == destination.Id).ExecuteUpdateAsync(s => s.SetProperty(d => d.IsActive, false)));
        var slipId = await ShipAsync(client, orderId, "2027-01-10");
        await CloseAsync(client, "2027-01-20", customer.Id);

        var slip = await DbAsync(db => db.SalesSlips.AsNoTracking().SingleAsync(s => s.Id == slipId));
        Assert.Equal("閉鎖する倉庫", slip.DeliveryName);
        Assert.NotNull(slip.InvoiceId);
    }
}
