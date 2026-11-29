using BusinessCore.Infrastructure.Persistence.Seed;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.Infrastructure.Persistence;

public static class DatabaseInitializer
{
    /// <summary>
    /// 起動時のデータベース準備。
    /// Database:MigrateOnStartup … マイグレーションを適用する（ローカル開発用。本番は CI/CD で適用する）。
    /// Database:SeedSampleData … サンプルの得意先・商品を入れる（デモ環境用）。
    /// </summary>
    public static async Task InitializeDatabaseAsync(this IServiceProvider services, IConfiguration configuration, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>();

        if (configuration.GetValue<bool>("Database:MigrateOnStartup"))
        {
            await db.Database.MigrateAsync(ct);
        }

        var seeder = scope.ServiceProvider.GetRequiredService<DataSeeder>();
        await seeder.SeedAsync(includeSampleData: configuration.GetValue<bool>("Database:SeedSampleData"), ct);
    }
}
