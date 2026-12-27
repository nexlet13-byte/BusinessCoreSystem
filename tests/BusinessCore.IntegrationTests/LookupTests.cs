using System.Net;
using BusinessCore.Application.Lookup;
using BusinessCore.Infrastructure.Identity;
using BusinessCore.Infrastructure.Persistence;
using BusinessCore.Infrastructure.Persistence.Seed;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>虫眼鏡の検索・コード入力の確定・再表示用の取得。種類ごとに確かめる。</summary>
public class LookupTests(BusinessCoreWebFactory factory) : IClassFixture<BusinessCoreWebFactory>, IAsyncLifetime
{
    public async Task InitializeAsync() => await factory.Services.GetRequiredService<DemoDataSeeder>().SeedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static readonly bool[] Flags = [false, true];

    private static readonly string?[] Keywords = [null, "", "あ", "1"];

    private async Task<HttpClient> ClientAsync(string userName = "admin@demo.local")
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync(userName);
        return client;
    }

    private async Task<T> InScopeAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    [Fact]
    public async Task 種類ごとに検索しコードで確定し再表示用に取得できる()
    {
        var customerId = await InScopeAsync(sp => sp.GetRequiredService<BusinessCoreDbContext>().DeliveryDestinations.Select(d => d.CustomerId).FirstAsync());

        await InScopeAsync(async sp =>
        {
            var service = sp.GetRequiredService<MasterLookupService>();
            var db = sp.GetRequiredService<BusinessCoreDbContext>();
            foreach (var type in Enum.GetValues<LookupType>())
            {
                foreach (var keyword in Keywords)
                {
                    foreach (var inactive in Flags)
                    {
                        await service.SearchAsync(type, keyword, 1, inactive, customerId);
                        await service.SearchAsync(type, keyword, 1, inactive);
                    }
                }
            }

            // コードで確定する（存在するコード・存在しないコード・無効を含む）。
            var customer = await db.Customers.AsNoTracking().FirstAsync();
            var product = await db.Products.AsNoTracking().FirstAsync();
            var employee = await db.Employees.AsNoTracking().FirstAsync();
            var department = await db.Departments.AsNoTracking().FirstAsync();
            var unit = await db.Units.AsNoTracking().FirstAsync();
            var destination = await db.DeliveryDestinations.AsNoTracking().FirstAsync();
            var supplier = await db.Suppliers.AsNoTracking().FirstAsync();
            Assert.NotNull(await service.FindByCodeAsync(LookupType.Customer, customer.Code));
            Assert.NotNull(await service.FindByCodeAsync(LookupType.Product, product.Code));
            Assert.NotNull(await service.FindByCodeAsync(LookupType.Employee, employee.Code));
            Assert.NotNull(await service.FindByCodeAsync(LookupType.Department, department.Code));
            Assert.NotNull(await service.FindByCodeAsync(LookupType.Unit, unit.Code));
            Assert.NotNull(await service.FindByCodeAsync(LookupType.Supplier, supplier.Code));
            Assert.NotNull(await service.FindByCodeAsync(LookupType.Destination, destination.Code, parentId: destination.CustomerId));
            Assert.Null(await service.FindByCodeAsync(LookupType.Destination, destination.Code));
            Assert.Null(await service.FindByCodeAsync(LookupType.SalesOrder, "x"));
            foreach (var type in new[] { LookupType.Customer, LookupType.Product, LookupType.Employee, LookupType.Department, LookupType.Unit, LookupType.Supplier })
            {
                Assert.Null(await service.FindByCodeAsync(type, "NO-SUCH-CODE"));
                Assert.Null(await service.FindByCodeAsync(type, null, includeInactive: true));
            }

            // 再表示用。
            Assert.Single(await service.GetByIdsAsync(LookupType.Customer, [customer.Id]));
            Assert.Single(await service.GetByIdsAsync(LookupType.Product, [product.Id]));
            Assert.Single(await service.GetByIdsAsync(LookupType.Employee, [employee.Id]));
            Assert.Single(await service.GetByIdsAsync(LookupType.Department, [department.Id]));
            Assert.Single(await service.GetByIdsAsync(LookupType.Unit, [unit.Id]));
            Assert.Single(await service.GetByIdsAsync(LookupType.Supplier, [supplier.Id]));
            Assert.Single(await service.GetByIdsAsync(LookupType.Destination, [destination.Id]));
            return 0;
        });
    }

    [Fact]
    public async Task 検索の窓口は種類ごとに使えて値の誤りは400になる()
    {
        var client = await ClientAsync();
        foreach (var type in new[] { "Customer", "Product", "SalesOrder", "Unit", "Department", "Employee", "Destination", "Supplier" })
        {
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(new Uri($"/Lookup/Search?type={type}&keyword=1&includeInactive=true&parentId=1", UriKind.Relative))).StatusCode);
            var byCode = await client.GetAsync(new Uri($"/Lookup/ByCode?type={type}&code=NO-SUCH&includeInactive=true", UriKind.Relative));
            Assert.Equal(HttpStatusCode.NotFound, byCode.StatusCode);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/Lookup/Balance?customerId=999999", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/Lookup/Address?postalCode=000-0000", UriKind.Relative))).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(new Uri("/Lookup/ConvertedPrice?price=100&conversion=1&newConversion=12", UriKind.Relative))).StatusCode);
        foreach (var bad in new[]
        {
            "price=abc&conversion=1&newConversion=2", "price=-1&conversion=1&newConversion=2", "price=1&conversion=0&newConversion=2",
            "price=1&conversion=1&newConversion=0", "price=1&conversion=1&newConversion=99999999",
            "price=79228162514264337593543950335&conversion=0.0001&newConversion=9999",
        })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(new Uri($"/Lookup/ConvertedPrice?{bad}", UriKind.Relative))).StatusCode);
        }
    }

    [Fact]
    public async Task 何の権限もないユーザーは検索も取引状況も使えない()
    {
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var result = await users.CreateAsync(new AppUser { UserName = "nobody@test.local", Email = "nobody@test.local", EmailConfirmed = true, DisplayName = "権限なし" }, "Pass!word123");
            Assert.True(result.Succeeded);
        }

        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var (_, token) = await client.GetFormAsync("/Account/Login");
        var login = await client.PostFormAsync("/Account/Login", token, new Dictionary<string, string> { ["Email"] = "nobody@test.local", ["Password"] = "Pass!word123" });
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);

        foreach (var url in new[]
        {
            "/Lookup/Search?type=Customer", "/Lookup/ByCode?type=Customer&code=1", "/Lookup/Balance?customerId=1", "/Lookup/DueDate?customerId=1",
            "/Lookup/ConvertedPrice?price=1&conversion=1&newConversion=2",
        })
        {
            var response = await client.GetAsync(new Uri(url, UriKind.Relative));
            Assert.True(
                response.StatusCode == HttpStatusCode.Forbidden
                || (response.StatusCode == HttpStatusCode.Redirect && response.Headers.Location!.OriginalString.Contains("AccessDenied", StringComparison.Ordinal)),
                $"{url} → {(int)response.StatusCode}");
        }

        // 権限のない画面は、ホームと担当者印以外は開けない。
        var home = await client.GetAsync(new Uri("/", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, home.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(new Uri("/MySeal", UriKind.Relative))).StatusCode);
    }
}
