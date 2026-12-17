using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Infrastructure.Persistence;
using BusinessCore.Infrastructure.Persistence.Seed;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>請求先を変更するときの、残高と未請求の伝票の警告。</summary>
public class BillingChangeWarningTests(BusinessCoreWebFactory factory) : IClassFixture<BusinessCoreWebFactory>, IAsyncLifetime
{
    public async Task InitializeAsync() => await factory.Services.GetRequiredService<DemoDataSeeder>().SeedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task 残高や未請求の伝票がある得意先の変更画面だけに警告を用意する()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>();
        var withSlips = await db.SalesSlips.Where(s => s.InvoiceId == null && !s.IsCashSale && s.Status != SalesSlipStatus.Cancelled)
            .Select(s => s.CustomerId).FirstAsync();
        var fresh = new Customer { Code = "T-WARN", Name = "取引のない会社", ClosingDayValues = [20] };
        db.Customers.Add(fresh);
        await db.SaveChangesAsync();

        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("admin@demo.local");

        var warned = await client.GetStringAsync($"/Customers/Edit/{withSlips}");
        Assert.Contains("js-billing-warning", warned, StringComparison.Ordinal);
        Assert.Contains("data-impact=\"slips\"", warned, StringComparison.Ordinal);

        Assert.DoesNotContain("js-billing-warning", await client.GetStringAsync($"/Customers/Edit/{fresh.Id}"), StringComparison.Ordinal);
        Assert.DoesNotContain("js-billing-warning", await client.GetStringAsync("/Customers/Create"), StringComparison.Ordinal);
    }
}
