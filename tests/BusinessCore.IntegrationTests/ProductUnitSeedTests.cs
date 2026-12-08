using BusinessCore.Domain.Masters;
using BusinessCore.Infrastructure.Persistence;
using BusinessCore.Infrastructure.Persistence.Seed;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

public class ProductUnitSeedTests(BusinessCoreWebFactory factory) : IClassFixture<BusinessCoreWebFactory>
{
    [Fact]
    public async Task 単位コードに欠番がある登録済みのデータベースでもケースを空いているコードで足す()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>();
        // 以前の状態：ケースがなく、コードは 01〜07 と、利用者が追加した 09。
        await db.ProductUnits.ExecuteDeleteAsync();
        await db.Units.Where(u => u.Code == "08" || u.Name == "ケース").ExecuteDeleteAsync();
        db.Units.Add(new UnitOfMeasure { Code = "09", Name = "ボール" });
        await db.SaveChangesAsync();
        var seeder = scope.ServiceProvider.GetRequiredService<DataSeeder>();

        // 起動時は、サンプルデータの設定に関係なく動く。サンプルなしでは単位を足さない。
        await seeder.SeedAsync(includeSampleData: false);
        Assert.False(await db.Units.AnyAsync(u => u.Name == "ケース"));

        await seeder.SeedAsync(includeSampleData: true);

        var added = await db.Units.SingleAsync(u => u.Name == "ケース");
        Assert.Equal("08", added.Code);
        Assert.Equal(2, await db.ProductUnits.CountAsync());
    }
}
