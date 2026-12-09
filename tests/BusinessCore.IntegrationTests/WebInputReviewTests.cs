using System.Net;
using BusinessCore.Domain.Masters;
using BusinessCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>全体レビュー（Web の入力と画面）の指摘を固定するテスト。</summary>
public class WebInputReviewTests(BusinessCoreWebFactory factory) : IClassFixture<BusinessCoreWebFactory>
{
    private async Task<HttpClient> AdminAsync()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("admin@demo.local");
        return client;
    }

    [Fact]
    public async Task 受注の区分に返品や割戻しの扱いは登録できない()
    {
        var client = await AdminAsync();
        var (_, token) = await client.GetFormAsync("/LineCategories/Create");

        var response = await client.PostFormAsync("/LineCategories/Create", token, new Dictionary<string, string>
        {
            ["SlipKind"] = $"{(int)SlipKind.SalesOrder}",
            ["Code"] = "RTN",
            ["Name"] = "受注の返品",
            ["Behavior"] = $"{(int)LineBehavior.Return}",
            ["IsActive"] = "true",
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("売上の区分だけで使えます", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        await using var scope = factory.Services.CreateAsyncScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>().LineCategories.AnyAsync(c => c.Code == "RTN"));
    }

    [Fact]
    public async Task 壊れた更新用の値を送っても500にならず競合として扱う()
    {
        var client = await AdminAsync();
        var (_, createToken) = await client.GetFormAsync("/Customers/Create");
        await client.PostFormAsync("/Customers/Create", createToken, new Dictionary<string, string>
        {
            ["Code"] = "T-BADRV", ["Name"] = "壊れた値", ["Honorific"] = "御中", ["ClosingType"] = "1",
            ["ClosingDays[0]"] = "20", ["PaymentMonthOffset"] = "1", ["PaymentDayValue"] = "10",
            ["RevenueRecognitionBasis"] = "1", ["IsActive"] = "true",
        });
        int id;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            id = (await scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>().Customers.SingleAsync(c => c.Code == "T-BADRV")).Id;
        }

        var (_, token) = await client.GetFormAsync($"/Customers/Edit/{id}");
        var response = await client.PostFormAsync($"/Customers/Edit/{id}", token, new Dictionary<string, string>
        {
            ["Code"] = "T-BADRV", ["Name"] = "壊れた値", ["Honorific"] = "御中", ["ClosingType"] = "1",
            ["ClosingDays[0]"] = "20", ["PaymentMonthOffset"] = "1", ["PaymentDayValue"] = "10",
            ["RevenueRecognitionBasis"] = "1", ["IsActive"] = "true", ["RowVersion"] = "***not-base64***",
        });

        Assert.NotEqual(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Contains("画面の情報が正しくありません", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 換算の単価はサーバーで計算して返す()
    {
        var client = await AdminAsync();

        var response = await client.GetAsync(new Uri("/Lookup/ConvertedPrice?price=1000&conversion=1&newConversion=12", UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("12000", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ログインしていないAjaxにはリダイレクトでなく401を返す()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/Lookup/ConvertedPrice?price=1&conversion=1&newConversion=1", UriKind.Relative));
        request.Headers.Add("X-Requested-With", "XMLHttpRequest");

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ログインしていない通常のリクエストはログイン画面へ移る()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await client.GetAsync(new Uri("/Customers", UriKind.Relative));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }

    [Theory]
    [InlineData("price=79228162514264337593543950335&conversion=0.5&newConversion=1")]
    [InlineData("price=10000000000000000000000000000&conversion=0.001&newConversion=1")]
    [InlineData("price=999999999999999&conversion=0.001&newConversion=99999")]
    [InlineData("price=abc&conversion=1&newConversion=1")]
    [InlineData("conversion=1&newConversion=1x")]
    public async Task 換算の単価は範囲外や読めない値を400にする(string query)
    {
        var client = await AdminAsync();

        var response = await client.GetAsync(new Uri($"/Lookup/ConvertedPrice?{query}", UriKind.Relative));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task 形式の違う値だけの明細行は空の行として消さずエラーを表示する()
    {
        var client = await AdminAsync();
        var customer = new Customer { Code = "T-BLANK", Name = "空行の確認" };
        int productId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>();
            db.Customers.Add(customer);
            await db.SaveChangesAsync();
            productId = await db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync();
        }

        var (_, token) = await client.GetFormAsync("/SalesOrders/Create");
        var response = await client.PostFormAsync("/SalesOrders/Create", token, new Dictionary<string, string>
        {
            ["CustomerId"] = $"{customer.Id}", ["OrderDate"] = "2027-01-10",
            ["Lines[0].ProductId"] = $"{productId}", ["Lines[0].Quantity"] = "1", ["Lines[0].UnitPrice"] = "105",
            ["Lines[1].Quantity"] = "１０", ["Lines[1].UnitPrice"] = "abc",
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await using var verify = factory.Services.CreateAsyncScope();
        Assert.False(await verify.ServiceProvider.GetRequiredService<BusinessCoreDbContext>().SalesOrders.AnyAsync(o => o.CustomerId == customer.Id));
    }
}
