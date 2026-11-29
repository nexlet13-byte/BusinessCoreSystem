using System.Net;
using BusinessCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

public class CompanyProfileTests(BusinessCoreWebFactory factory) : IClassFixture<BusinessCoreWebFactory>
{
    [Fact]
    public async Task 登録番号は全角やハイフン入りでも正規化して保存する()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("accounting@demo.local");
        var (html, token) = await client.GetFormAsync("/Company/Edit");

        var response = await client.PostFormAsync("/Company/Edit", token, new Dictionary<string, string>
        {
            ["Name"] = "株式会社テスト",
            ["InvoiceRegistrationNumber"] = "Ｔ１２３４-５６７８-９０１２３",
            ["TaxRounding"] = "1",
            ["RowVersion"] = WebClientExtensions.RowVersionOf(html),
        });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var profile = await scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>().CompanyProfiles.SingleAsync();
        Assert.Equal("T1234567890123", profile.InvoiceRegistrationNumber);
    }

    [Fact]
    public async Task 桁数が違う登録番号は保存できない()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("accounting@demo.local");
        var (_, token) = await client.GetFormAsync("/Company/Edit");

        var response = await client.PostFormAsync("/Company/Edit", token, new Dictionary<string, string>
        {
            ["Name"] = "株式会社テスト",
            ["InvoiceRegistrationNumber"] = "T123",
            ["TaxRounding"] = "1",
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("登録番号は「T」＋13桁の数字で入力してください。", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }
}
