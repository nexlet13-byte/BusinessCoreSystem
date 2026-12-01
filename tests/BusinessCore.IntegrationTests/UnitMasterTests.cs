using System.Net;
using BusinessCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

public class UnitMasterTests(BusinessCoreWebFactory factory) : IClassFixture<BusinessCoreWebFactory>
{
    private async Task<HttpClient> ClientAsync(string userName = "sales@demo.local")
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync(userName);
        return client;
    }

    private async Task<T> QueryAsync<T>(Func<BusinessCoreDbContext, Task<T>> query)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>());
    }

    private static Dictionary<string, string> Form(string code, string name)
        => new() { ["Code"] = code, ["Name"] = name, ["IsActive"] = "true" };

    [Fact]
    public async Task 単位を登録して商品で使い虫眼鏡の検索に出る()
    {
        var client = await ClientAsync();
        var (_, token) = await client.GetFormAsync("/Units/Create");
        var created = await client.PostFormAsync("/Units/Create", token, Form("u-01", "ケース"));
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        var unitId = await QueryAsync(db => db.Units.Where(u => u.Code == "U-01").Select(u => u.Id).SingleAsync());

        var (_, productToken) = await client.GetFormAsync("/Products/Create");
        var response = await client.PostFormAsync("/Products/Create", productToken, new Dictionary<string, string>
        {
            ["Code"] = "T-UNIT",
            ["Name"] = "単位の確認",
            ["UnitId"] = $"{unitId}",
            ["UnitPrice"] = "10",
            ["TaxCategory"] = "1",
            ["IsActive"] = "true",
        });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("ケース", await client.GetStringAsync("/Products?keyword=T-UNIT"), StringComparison.Ordinal);
        // 一覧の検索欄は、コードを指定すると名称を表示する。
        Assert.Contains("title=\"ケース\"", await client.GetStringAsync("/Units?keyword=u-01"), StringComparison.Ordinal);
        Assert.Contains("\"code\":\"U-01\"", await client.GetStringAsync("/Lookup/Search?type=unit&keyword=u-01"), StringComparison.Ordinal);
        Assert.Contains("\"unit\":\"\\u30B1\\u30FC\\u30B9\"", await client.GetStringAsync("/Lookup/ByCode?type=product&code=t-unit"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 郵便番号から住所を引ける()
    {
        var client = await ClientAsync();

        var found = await client.GetStringAsync("/Lookup/Address?postalCode=" + Uri.EscapeDataString("１００-0001"));
        var missing = await client.GetAsync(new Uri("/Lookup/Address?postalCode=000", UriKind.Relative));

        using var json = System.Text.Json.JsonDocument.Parse(found);
        Assert.Equal("東京都千代田区千代田", json.RootElement.GetProperty("address").GetString());
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task 同じコードや長すぎる名称は登録できない()
    {
        var client = await ClientAsync();
        var (_, token) = await client.GetFormAsync("/Units/Create");

        var duplicate = await client.PostFormAsync("/Units/Create", token, Form("01", "重複"));
        var tooLong = await client.PostFormAsync("/Units/Create", token, Form("U-LONG", "あいうえおかきくけこさ"));

        Assert.Contains("コード「01」はすでに使われています。", await duplicate.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Contains("名称は10文字以内で入力してください。", await tooLong.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 経理は単位を照会できるが登録できない()
    {
        var client = await ClientAsync("accounting@demo.local");

        var list = await client.GetAsync(new Uri("/Units", UriKind.Relative));
        var create = await client.GetAsync(new Uri("/Units/Create", UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, create.StatusCode);
        Assert.Contains("AccessDenied", create.Headers.Location!.ToString(), StringComparison.Ordinal);
    }
}
