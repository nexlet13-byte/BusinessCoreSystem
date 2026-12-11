using System.Net;
using System.Text.RegularExpressions;
using BusinessCore.Domain.Masters;
using BusinessCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>全体レビュー（入金と入力の検証）の指摘を固定するテスト。</summary>
public class ValidationReviewTests(BusinessCoreWebFactory factory) : IClassFixture<BusinessCoreWebFactory>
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
        var customer = new Customer { Code = code, Name = "検証の確認" };
        await DbAsync(async db =>
        {
            db.Customers.Add(customer);
            return await db.SaveChangesAsync();
        });
        return customer;
    }

    private Task<int> CategoryAsync(string code)
        => DbAsync(db => db.LineCategories.Where(c => c.SlipKind == SlipKind.Receipt && c.Code == code).Select(c => c.Id).SingleAsync());

    private async Task<HttpResponseMessage> PostReceiptAsync(HttpClient client, Customer customer, Dictionary<string, string> lines)
    {
        var (_, token) = await client.GetFormAsync("/Receipts/Create");
        var fields = new Dictionary<string, string> { ["CustomerId"] = $"{customer.Id}", ["ReceiptDate"] = "2027-02-10" };
        foreach (var (key, value) in lines)
        {
            fields[key] = value;
        }

        return await client.PostFormAsync("/Receipts/Create", token, fields);
    }

    private Task<int> ReceiptCountAsync(int customerId) => DbAsync(db => db.Receipts.CountAsync(r => r.CustomerId == customerId));

    [Fact]
    public async Task 入金差額だけのマイナスの入金は登録できない()
    {
        var client = await ClientAsync();
        var customer = await CustomerAsync("T-NEG");
        var difference = await CategoryAsync("10");

        var response = await PostReceiptAsync(client, customer, new() { ["Lines[0].LineCategoryId"] = $"{difference}", ["Lines[0].Amount"] = "-100" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, await ReceiptCountAsync(customer.Id));
    }

    [Fact]
    public async Task カンマ区切りの金額で入金を登録できる()
    {
        var client = await ClientAsync();
        var customer = await CustomerAsync("T-COMMA");
        var transfer = await CategoryAsync("01");

        var response = await PostReceiptAsync(client, customer, new() { ["Lines[0].LineCategoryId"] = $"{transfer}", ["Lines[0].Amount"] = "1,234,567" });

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Equal(1234567m, await DbAsync(db => db.Receipts.Where(r => r.CustomerId == customer.Id).Select(r => r.Total).SingleAsync()));
    }

    [Fact]
    public async Task 摘要だけを入力した入金の行は金額の入力漏れとしてエラーになる()
    {
        var client = await ClientAsync();
        var customer = await CustomerAsync("T-NOTE");
        var transfer = await CategoryAsync("01");

        var response = await PostReceiptAsync(client, customer, new()
        {
            ["Lines[0].LineCategoryId"] = $"{transfer}", ["Lines[0].Amount"] = "1000",
            ["Lines[1].LineCategoryId"] = $"{transfer}", ["Lines[1].Note"] = "途中の行",
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, await ReceiptCountAsync(customer.Id));
    }

    [Fact]
    public async Task 同じ受注行を出荷の行に重複して送ると受け付けない()
    {
        var client = await ClientAsync();
        var customer = await CustomerAsync("T-DUP");
        var productId = await DbAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());
        var (_, orderToken) = await client.GetFormAsync("/SalesOrders/Create");
        var created = await client.PostFormAsync("/SalesOrders/Create", orderToken, new Dictionary<string, string>
        {
            ["CustomerId"] = $"{customer.Id}", ["OrderDate"] = "2027-01-10",
            ["Lines[0].ProductId"] = $"{productId}", ["Lines[0].Quantity"] = "4", ["Lines[0].UnitPrice"] = "105",
        });
        var orderId = int.Parse(created.Headers.Location!.ToString().Split('/')[^1]);

        var (html, token) = await client.GetFormAsync($"/SalesSlips/Create?orderId={orderId}");
        var response = await client.PostFormAsync("/SalesSlips/Create", token, new Dictionary<string, string>
        {
            ["OrderId"] = $"{orderId}", ["ShipmentDate"] = "2027-01-10", ["OrderRowVersion"] = ValueOf(html, "OrderRowVersion"),
            ["Lines[0].OrderLineNo"] = "1", ["Lines[0].Quantity"] = "1",
            ["Lines[1].OrderLineNo"] = "1", ["Lines[1].Quantity"] = "3",
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, await DbAsync(db => db.SalesSlips.CountAsync(s => s.SalesOrderId == orderId)));
    }
}
