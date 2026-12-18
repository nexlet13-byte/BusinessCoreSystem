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
            ["InvoiceRegistrationNumber"] = "Ｔ７１２３-４５６７-８９０１２",
            ["TaxRounding"] = "1",
            ["RowVersion"] = WebClientExtensions.RowVersionOf(html),
        });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var profile = await scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>().CompanyProfiles.SingleAsync();
        Assert.Equal("T7123456789012", profile.InvoiceRegistrationNumber);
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

    [Fact]
    public async Task チェックディジットが合わない登録番号は保存できない()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("accounting@demo.local");
        var (html, token) = await client.GetFormAsync("/Company/Edit");

        var response = await client.PostFormAsync("/Company/Edit", token, new Dictionary<string, string>
        {
            ["Name"] = "株式会社テスト",
            ["InvoiceRegistrationNumber"] = "T1234567890123",
            ["TaxRounding"] = "1",
            ["RowVersion"] = WebClientExtensions.RowVersionOf(html),
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("検査用数字", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 仕訳があると決算月は変更できない()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("accounting@demo.local");
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>();
            var ids = await db.Accounts.ToDictionaryAsync(a => a.Code, a => a.Id);
            db.JournalEntries.Add(BusinessCore.Domain.Accounting.JournalEntry.Create(BusinessCore.Domain.Accounting.JournalSourceType.Sales, "T-FM", new DateOnly(2031, 4, 10), "確認",
                [BusinessCore.Domain.Accounting.JournalLine.OfDebit(ids["1130"], 100), BusinessCore.Domain.Accounting.JournalLine.OfCredit(ids["4110"], 100)]));
            await db.SaveChangesAsync();
        }

        var (html, token) = await client.GetFormAsync("/Company/Edit");
        var before = await CurrentMonthAsync();
        var response = await client.PostFormAsync("/Company/Edit", token, new Dictionary<string, string>
        {
            ["Name"] = "株式会社テスト",
            ["InvoiceRegistrationNumber"] = "T7123456789012",
            ["TaxRounding"] = "1",
            ["FiscalClosingMonth"] = before == 9 ? "6" : "9",
            ["RowVersion"] = WebClientExtensions.RowVersionOf(html),
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("決算月は変更できません", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(before, await CurrentMonthAsync());
    }

    private async Task<int> CurrentMonthAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>().CompanyProfiles.SingleAsync()).FiscalClosingMonth;
    }
}
