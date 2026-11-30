using System.Text.RegularExpressions;
using BusinessCore.Infrastructure.Persistence;
using BusinessCore.Infrastructure.Persistence.Seed;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>業務テーブルに外部キー制約がないことと、参照切れの確認 SQL。</summary>
public class ForeignKeyTests(BusinessCoreWebFactory factory) : IClassFixture<BusinessCoreWebFactory>
{
    private static string CheckSql()
    {
        using var stream = typeof(ForeignKeyTests).Assembly.GetManifestResourceStream("check-references.sql")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().TrimEnd().TrimEnd(';');
    }

    // リポジトリに置いた固定の SQL ファイルを実行するだけで、利用者の入力は含まない。
#pragma warning disable EF1002
    private static async Task<List<string>> BrokenReferencesAsync(BusinessCoreDbContext db)
        => await db.Database
            .SqlQueryRaw<string>($"SELECT CONCAT(c.TableName, '.', c.ColumnName) AS [Value] FROM ({CheckSql()}) AS c")
            .ToListAsync();
#pragma warning restore EF1002

    [Fact]
    public async Task 業務テーブルに外部キー制約を作らない()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>();

        var tables = await db.Database
            .SqlQueryRaw<string>("SELECT OBJECT_NAME(parent_object_id) AS [Value] FROM sys.foreign_keys")
            .ToListAsync();

        Assert.NotEmpty(tables); // ログイン用のテーブルには残る
        Assert.All(tables, t => Assert.StartsWith("AspNet", t, StringComparison.Ordinal));
    }

    [Fact]
    public async Task 確認SQLはモデルのすべての関係を調べる()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>();

        var expected = db.Model.GetEntityTypes()
            .SelectMany(e => e.GetForeignKeys())
            .Where(f => !f.DeclaringEntityType.GetTableName()!.StartsWith("AspNet", StringComparison.Ordinal))
            .Select(f => $"{f.DeclaringEntityType.GetTableName()}.{f.Properties.Single().Name}")
            .Order(StringComparer.Ordinal)
            .ToList();
        var actual = Regex.Matches(CheckSql(), @"SELECT N'(\w+)' AS TableName, N'(\w+)' AS ColumnName")
            .Select(m => $"{m.Groups[1].Value}.{m.Groups[2].Value}")
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(expected, actual);
    }

    [Fact]
    public async Task 確認SQLは参照切れだけを返す()
    {
        await factory.Services.GetRequiredService<DemoDataSeeder>().SeedAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>();
        Assert.Empty(await BrokenReferencesAsync(db));

        // 手直しで、存在しない得意先を指してしまった場合。DB は止めないが、確認 SQL で見つかる。
        var broken = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlRawAsync("UPDATE TOP (1) Receipts SET CustomerId = 999999");
            var found = await BrokenReferencesAsync(db);
            await transaction.RollbackAsync();
            return found;
        });
        Assert.Equal(["Receipts.CustomerId"], broken);
    }
}
