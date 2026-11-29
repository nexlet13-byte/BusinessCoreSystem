using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BusinessCore.IntegrationTests;

public class AuthenticationTests(BusinessCoreWebFactory factory) : IClassFixture<BusinessCoreWebFactory>
{
    private HttpClient CreateClient() => factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    [Fact]
    public async Task 未ログインで業務画面を開くとログイン画面へ移動する()
    {
        var response = await CreateClient().GetAsync(new Uri("/Customers", UriKind.Relative));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith("/Account/Login", response.Headers.Location?.PathAndQuery, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ログイン画面にデモユーザーのボタンが表示される()
    {
        var html = await CreateClient().GetStringAsync(new Uri("/Account/Login", UriKind.Relative));

        Assert.Contains("デモユーザーでログイン", html, StringComparison.Ordinal);
        Assert.Contains("sales@demo.local", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 登録されていないユーザー名ではデモログインできない()
    {
        var client = CreateClient();
        var (_, token) = await client.GetFormAsync("/Account/Login");

        var response = await client.PostFormAsync("/Account/DemoLogin", token, new Dictionary<string, string> { ["userName"] = "attacker@example.com" });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("sales@demo.local", "/Company/Edit", false)]       // 営業は自社情報（経理の権限）を変更できない
    [InlineData("accounting@demo.local", "/Company/Edit", true)]
    [InlineData("accounting@demo.local", "/Customers/Create", false)] // 経理は得意先を登録できない
    [InlineData("sales@demo.local", "/Customers/Create", true)]
    [InlineData("admin@demo.local", "/Company/Edit", true)]
    [InlineData("admin@demo.local", "/Customers/Create", true)]
    public async Task ロールごとに使える画面が違う(string userName, string url, bool allowed)
    {
        var client = CreateClient();
        await client.DemoLoginAsync(userName);

        var response = await client.GetAsync(new Uri(url, UriKind.Relative));

        if (allowed)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        else
        {
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.StartsWith("/Account/AccessDenied", response.Headers.Location?.PathAndQuery, StringComparison.Ordinal);
        }
    }
}
