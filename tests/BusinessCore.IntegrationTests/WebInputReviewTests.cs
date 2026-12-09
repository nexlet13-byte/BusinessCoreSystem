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
}
