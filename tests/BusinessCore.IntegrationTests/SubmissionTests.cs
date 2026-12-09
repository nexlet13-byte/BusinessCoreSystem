using System.Net;
using System.Text.RegularExpressions;
using BusinessCore.Domain.Masters;
using BusinessCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>登録の二重送信（送信番号）のテスト。</summary>
public class SubmissionTests(BusinessCoreWebFactory factory) : IClassFixture<BusinessCoreWebFactory>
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

    private static string ValueOf(string html, string name)
        => WebUtility.HtmlDecode(Regex.Match(html, $"name=\"{name}\" value=\"([^\"]+)\"").Groups[1].Value);

    private async Task<Customer> CustomerAsync(string code)
    {
        var customer = new Customer { Code = code, Name = "二重送信の確認" };
        await DbAsync(async db =>
        {
            db.Customers.Add(customer);
            return await db.SaveChangesAsync();
        });
        return customer;
    }

    private static string Id(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return response.Headers.Location!.ToString();
    }

    [Fact]
    public async Task 登録画面は送信番号を持ち開くたびに変わる()
    {
        var client = await ClientAsync();

        var first = ValueOf((await client.GetFormAsync("/Receipts/Create")).Html, "SubmissionToken");
        var second = ValueOf((await client.GetFormAsync("/Receipts/Create")).Html, "SubmissionToken");

        Assert.True(Guid.TryParse(first, out _));
        Assert.NotEqual(first, second);
    }

    [Fact]
    public async Task 同じ送信番号で受注を2回送信しても1件しか登録されない()
    {
        var client = await ClientAsync();
        var customer = await CustomerAsync("T-SUB1");
        var productId = await DbAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());
        var (html, token) = await client.GetFormAsync("/SalesOrders/Create");
        var fields = new Dictionary<string, string>
        {
            ["SubmissionToken"] = ValueOf(html, "SubmissionToken"),
            ["CustomerId"] = $"{customer.Id}", ["OrderDate"] = "2027-01-10",
            ["Lines[0].ProductId"] = $"{productId}", ["Lines[0].Quantity"] = "1", ["Lines[0].UnitPrice"] = "105",
        };

        var first = Id(await client.PostFormAsync("/SalesOrders/Create", token, fields));
        var second = Id(await client.PostFormAsync("/SalesOrders/Create", token, fields));

        Assert.Equal(first, second);
        Assert.Equal(1, await DbAsync(db => db.SalesOrders.CountAsync(o => o.CustomerId == customer.Id)));
    }

    [Fact]
    public async Task 同じ送信番号で入金を同時に送信しても1件しか登録されない()
    {
        var client = await ClientAsync();
        var customer = await CustomerAsync("T-SUB2");
        var category = await DbAsync(db => db.LineCategories.Where(c => c.SlipKind == SlipKind.Receipt && c.Code == "01").Select(c => c.Id).SingleAsync());
        var (html, token) = await client.GetFormAsync("/Receipts/Create");
        var fields = new Dictionary<string, string>
        {
            ["SubmissionToken"] = ValueOf(html, "SubmissionToken"),
            ["CustomerId"] = $"{customer.Id}", ["ReceiptDate"] = "2027-02-10",
            ["Lines[0].LineCategoryId"] = $"{category}", ["Lines[0].Amount"] = "1000",
        };

        var results = await Task.WhenAll(
            client.PostFormAsync("/Receipts/Create", token, fields), client.PostFormAsync("/Receipts/Create", token, fields));

        Assert.Equal(Id(results[0]), Id(results[1]));
        Assert.Equal(1, await DbAsync(db => db.Receipts.CountAsync(r => r.CustomerId == customer.Id)));
    }

    [Fact]
    public async Task 同じ送信番号で出荷を2回送信しても1件しか登録されない()
    {
        var client = await ClientAsync();
        var customer = await CustomerAsync("T-SUB3");
        var productId = await DbAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());
        var (_, orderToken) = await client.GetFormAsync("/SalesOrders/Create");
        var created = await client.PostFormAsync("/SalesOrders/Create", orderToken, new Dictionary<string, string>
        {
            ["CustomerId"] = $"{customer.Id}", ["OrderDate"] = "2027-01-10",
            ["Lines[0].ProductId"] = $"{productId}", ["Lines[0].Quantity"] = "4", ["Lines[0].UnitPrice"] = "105",
        });
        var orderId = int.Parse(Id(created).Split('/')[^1]);

        var (html, token) = await client.GetFormAsync($"/SalesSlips/Create?orderId={orderId}");
        var fields = new Dictionary<string, string>
        {
            ["SubmissionToken"] = ValueOf(html, "SubmissionToken"),
            ["OrderId"] = $"{orderId}", ["ShipmentDate"] = "2027-01-10", ["OrderRowVersion"] = ValueOf(html, "OrderRowVersion"),
            ["Lines[0].OrderLineNo"] = "1", ["Lines[0].Quantity"] = "1",
        };

        var first = Id(await client.PostFormAsync("/SalesSlips/Create", token, fields));
        var second = Id(await client.PostFormAsync("/SalesSlips/Create", token, fields));

        Assert.Equal(first, second);
        Assert.Equal(1, await DbAsync(db => db.SalesSlips.CountAsync(s => s.SalesOrderId == orderId)));
    }

    [Fact]
    public async Task 同じ送信番号で直接売上を2回送信しても1件しか登録されない()
    {
        var client = await ClientAsync();
        var customer = await CustomerAsync("T-SUB4");
        var productId = await DbAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());
        var (html, token) = await client.GetFormAsync("/SalesSlips/Direct");
        var fields = new Dictionary<string, string>
        {
            ["SubmissionToken"] = ValueOf(html, "SubmissionToken"),
            ["CustomerId"] = $"{customer.Id}", ["SalesDate"] = "2027-01-10",
            ["Lines[0].ProductId"] = $"{productId}", ["Lines[0].Quantity"] = "1", ["Lines[0].UnitPrice"] = "105",
        };

        var first = Id(await client.PostFormAsync("/SalesSlips/Direct", token, fields));
        var second = Id(await client.PostFormAsync("/SalesSlips/Direct", token, fields));

        Assert.Equal(first, second);
        Assert.Equal(1, await DbAsync(db => db.SalesSlips.CountAsync(s => s.CustomerId == customer.Id)));
    }

    [Fact]
    public async Task 同じ送信番号で出荷を同時に送信しても全部が同じ伝票を指し1件しか登録されない()
    {
        var client = await ClientAsync();
        var customer = await CustomerAsync("T-SUB5");
        var productId = await DbAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());
        var (_, orderToken) = await client.GetFormAsync("/SalesOrders/Create");
        var created = await client.PostFormAsync("/SalesOrders/Create", orderToken, new Dictionary<string, string>
        {
            ["CustomerId"] = $"{customer.Id}", ["OrderDate"] = "2027-01-10",
            ["Lines[0].ProductId"] = $"{productId}", ["Lines[0].Quantity"] = "4", ["Lines[0].UnitPrice"] = "105",
        });
        var orderId = int.Parse(Id(created).Split('/')[^1]);
        var (html, token) = await client.GetFormAsync($"/SalesSlips/Create?orderId={orderId}");
        var fields = new Dictionary<string, string>
        {
            ["SubmissionToken"] = ValueOf(html, "SubmissionToken"),
            ["OrderId"] = $"{orderId}", ["ShipmentDate"] = "2027-01-10", ["OrderRowVersion"] = ValueOf(html, "OrderRowVersion"),
            ["Lines[0].OrderLineNo"] = "1", ["Lines[0].Quantity"] = "1",
        };

        var responses = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => client.PostFormAsync("/SalesSlips/Create", token, fields)));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Redirect, r.StatusCode));
        Assert.Single(responses.Select(r => r.Headers.Location!.ToString()).Distinct());
        Assert.Equal(1, await DbAsync(db => db.SalesSlips.CountAsync(s => s.SalesOrderId == orderId)));
    }
}
