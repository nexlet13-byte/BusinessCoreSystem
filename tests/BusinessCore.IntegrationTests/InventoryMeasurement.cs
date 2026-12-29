using System.Diagnostics;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Inventory;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Inventory;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace BusinessCore.IntegrationTests;

/// <summary>
/// 在庫の測定（手動で実行する）。同時払出の競合、照合・作り直しの時間、受払簿の索引の効果を測る。
/// 普段のテストでは飛ばす。測るときは、Skip を外して実行する。件数は環境変数で変えられる（INV_MEASURE_ROWS＝受払の件数。既定は 200000）。
/// 大量のデータは、テスト用のデータベース（このクラスだけの使い捨て）に、SQL で直接入れる（商品・倉庫の Id は実在しなくてよい。外部キーは作っていない）。
/// </summary>
public class InventoryMeasurement(BusinessCoreWebFactory factory, ITestOutputHelper output) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private static readonly DateOnly Day = new(2027, 5, 10);

    private static int Rows => int.TryParse(Environment.GetEnvironmentVariable("INV_MEASURE_ROWS"), out var n) ? n : 200_000;

    private Task<T> InTransactionAsync<T>(Func<IInventoryLedger, CancellationToken, Task<T>> action)
        => WithAsync(sp =>
        {
            var db = sp.GetRequiredService<IAppDbContext>();
            var ledger = sp.GetRequiredService<IInventoryLedger>();
            return db.ExecuteInTransactionAsync(
                async ct =>
                {
                    var result = await action(ledger, ct);
                    await db.SaveChangesAsync(ct);
                    return result;
                },
                _ => Task.FromResult(false));
        });

    private static double Percentile(List<double> sorted, double p) => sorted[Math.Min(sorted.Count - 1, (int)(sorted.Count * p))];

    [Fact(Skip = "測定用（手動で実行する）")]
    public async Task 同時払出の競合を測る()
    {
        const int Operations = 128;
        var tag = Guid.NewGuid().ToString("N")[..5];
        var warehouse = await WarehouseIdAsync($"T-MW{tag}");
        var products = new List<int>();
        for (var i = 0; i < 16; i++)
        {
            products.Add(await StockProductIdAsync($"T-M{tag}{i}"));
        }

        foreach (var (label, spread) in new[] { ("同じ商品・同じ倉庫に集中", 1), ("商品が16に分かれる", 16) })
        {
            foreach (var concurrency in new[] { 1, 4, 16, 32 })
            {
                // 1個ずつ払い出す。在庫は十分に置く。
                foreach (var p in products.Take(spread))
                {
                    await InTransactionAsync(async (ledger, ct) =>
                    {
                        await ledger.ReceiveAsync(new InventoryMovementRequest(InventoryMovementKind.Opening, Day, p, warehouse, "IO00000001", 1), 100_000, 10_000_000, ct);
                        return 0;
                    });
                }

                var latencies = new List<double>();
                var failures = 0;
                using var gate = new SemaphoreSlim(concurrency);
                var wall = Stopwatch.StartNew();
                await Task.WhenAll(Enumerable.Range(0, Operations).Select(async i =>
                {
                    await gate.WaitAsync();
                    try
                    {
                        var watch = Stopwatch.StartNew();
                        await InTransactionAsync((ledger, ct) => ledger.IssueAsync(
                            new InventoryMovementRequest(InventoryMovementKind.OpeningCancel, Day, products[i % spread], warehouse, "SL00000001", 1), 1, ct));
                        lock (latencies)
                        {
                            latencies.Add(watch.Elapsed.TotalMilliseconds);
                        }
                    }
                    catch (Exception e) when (e is DomainException or DbUpdateException or SqlException or InvalidOperationException)
                    {
                        Interlocked.Increment(ref failures);
                    }
                    finally
                    {
                        gate.Release();
                    }
                }));

                var total = wall.Elapsed.TotalSeconds;
                latencies.Sort();
                output.WriteLine($"{label}／同時 {concurrency}: {Operations} 件を {total:F2} 秒（{Operations / total:F0} 件/秒）、1件あたり 中央 {Percentile(latencies, 0.5):F0}ms・95% {Percentile(latencies, 0.95):F0}ms・最大 {latencies[^1]:F0}ms、失敗 {failures}");
            }
        }

        var mismatch = await WithAsync(sp => sp.GetRequiredService<IInventoryMaintenance>().CheckAsync());
        output.WriteLine($"測定後の照合: 食い違い {mismatch.MismatchCount} 件");
    }

    [Fact(Skip = "測定用（手動で実行する）")]
    public async Task 照合と作り直しの時間を測る()
    {
        foreach (var rows in new[] { Rows / 10, Rows })
        {
            _ = await ResetBulkAsync();
            // 受払 rows 件を、商品 rows/20 × 倉庫 4 の組に分ける（1組あたり約5件。在庫の行は rows/5）。
            var groups = Math.Max(1, rows / 5);
            await BulkInsertAsync(rows, groups);
            var balances = await DbAsync(db => db.InventoryBalances.CountAsync());
            output.WriteLine($"受払 {rows:N0} 件、在庫の行 {balances:N0}");

            await WithAsync(sp => sp.GetRequiredService<IInventoryMaintenance>().CheckAsync());
            var times = new List<double>();
            for (var r = 0; r < 3; r++)
            {
                var watch = Stopwatch.StartNew();
                var check = await WithAsync(sp => sp.GetRequiredService<IInventoryMaintenance>().CheckAsync());
                times.Add(watch.Elapsed.TotalMilliseconds);
                Assert.Equal(0, check.MismatchCount);
            }

            output.WriteLine($"  照合: {string.Join(" / ", times.Select(t => $"{t:F0}ms"))}");
            var rebuild = Stopwatch.StartNew();
            await WithAsync(sp => sp.GetRequiredService<IInventoryMaintenance>().RebuildAsync());
            output.WriteLine($"  作り直し: {rebuild.Elapsed.TotalMilliseconds:F0}ms");
        }

        _ = await ResetBulkAsync();
    }

    [Fact(Skip = "測定用（手動で実行する）")]
    public async Task 受払簿の索引の効果を測る()
    {
        var tag = Guid.NewGuid().ToString("N")[..5];
        var product = await StockProductIdAsync($"T-MX{tag}");
        var warehouse = await WarehouseIdAsync($"T-MX{tag}");
        _ = await ResetBulkAsync();

        // 周りの商品の受払（ノイズ）と、測る商品1つの受払（全体の 1/4。2倉庫）。
        await BulkInsertAsync(Rows, Math.Max(1, Rows / 5));
        var target = Rows / 4;
        await DbAsync(db => db.Database.ExecuteSqlAsync($"""
            ;WITH n AS (SELECT TOP ({target}) ROW_NUMBER() OVER (ORDER BY (SELECT 1)) AS i FROM sys.all_objects a CROSS JOIN sys.all_objects b CROSS JOIN sys.all_objects c)
            INSERT INTO [InventoryMovements] ([MovementDate], [ProductId], [WarehouseId], [LotId], [Kind], [Quantity], [Amount], [DocumentNumber], [LineNo], [CreatedAt], [CreatedBy])
            SELECT DATEADD(DAY, i % 730, '2025-01-01'), {product}, {warehouse}, 0, 1, 10, 1000, 'BULK', 1, SYSUTCDATETIME(), 'measure' FROM n
            """));
        var all = await DbAsync(db => db.InventoryMovements.CountAsync());
        output.WriteLine($"受払 全体 {all:N0} 件、測る商品 {target:N0} 件（2025-01-01 から 730 日に分散）");

        var scenarios = new (string Name, InventoryMovementSearch Search)[]
        {
            ("日付順・1ページ目", new(product, Order: InventoryMovementOrder.ByDate)),
            ("日付順・1か月", new(product, From: new DateOnly(2026, 3, 1), To: new DateOnly(2026, 3, 31))),
            ("日付順・深いページ（200）", new(product, Order: InventoryMovementOrder.ByDate, Page: 200)),
            ("登録順・1ページ目", new(product, Order: InventoryMovementOrder.ByRegistration)),
            ("倉庫を指定・1ページ目", new(product, WarehouseId: warehouse)),
        };

        await RunScenariosAsync("索引なし（今の構成: ProductId, WarehouseId, MovementDate）", scenarios);

        await DbAsync(db => db.Database.ExecuteSqlRawAsync("CREATE INDEX [IX_Measure_Product_Date_Id] ON [InventoryMovements] ([ProductId], [MovementDate], [Id]) INCLUDE ([WarehouseId], [Quantity], [Amount])"));
        try
        {
            await RunScenariosAsync("候補の索引あり（ProductId, MovementDate, Id）INCLUDE（WarehouseId, Quantity, Amount）", scenarios);
        }
        finally
        {
            await DbAsync(db => db.Database.ExecuteSqlRawAsync("DROP INDEX [IX_Measure_Product_Date_Id] ON [InventoryMovements]"));
            _ = await ResetBulkAsync();
        }
    }

    private async Task RunScenariosAsync(string title, (string Name, InventoryMovementSearch Search)[] scenarios)
    {
        output.WriteLine(title);
        await WithAsync(sp => sp.GetRequiredService<InventoryMovementService>().SearchAsync(scenarios[0].Search));
        foreach (var (name, search) in scenarios)
        {
            var times = new List<double>();
            for (var r = 0; r < 3; r++)
            {
                var watch = Stopwatch.StartNew();
                await WithAsync(sp => sp.GetRequiredService<InventoryMovementService>().SearchAsync(search));
                times.Add(watch.Elapsed.TotalMilliseconds);
            }

            output.WriteLine($"  {name}: {string.Join(" / ", times.Select(t => $"{t:F0}ms"))}");
        }
    }

    /// <summary>測定用の受払と在庫（商品・倉庫の Id が 1,000,000 以上）を、SQL でまとめて入れる。受払の合計と在庫は一致させる。</summary>
    private async Task BulkInsertAsync(int rows, int groups)
    {
        await DbAsync(async db =>
        {
            db.Database.SetCommandTimeout(600);
            await db.Database.ExecuteSqlAsync($"""
                ;WITH n AS (SELECT TOP ({rows}) ROW_NUMBER() OVER (ORDER BY (SELECT 1)) AS i FROM sys.all_objects a CROSS JOIN sys.all_objects b CROSS JOIN sys.all_objects c)
                INSERT INTO [InventoryMovements] ([MovementDate], [ProductId], [WarehouseId], [LotId], [Kind], [Quantity], [Amount], [DocumentNumber], [LineNo], [CreatedAt], [CreatedBy])
                SELECT DATEADD(DAY, i % 730, '2025-01-01'), 1000000 + (i % {groups}) / 4, 1000000 + (i % {groups}) % 4, 0, 1, 10, 1000, 'BULK', 1, SYSUTCDATETIME(), 'measure' FROM n
                """);
            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO [InventoryBalances] ([ProductId], [WarehouseId], [LotId], [Quantity], [Amount])
                SELECT [ProductId], [WarehouseId], [LotId], SUM([Quantity]), SUM([Amount]) FROM [InventoryMovements] WHERE [ProductId] >= 1000000 GROUP BY [ProductId], [WarehouseId], [LotId]
                """);
            return 0;
        });
    }

    /// <summary>測定用に入れた受払と在庫を消す（次の測定や、後片付けの照合に残さない）。</summary>
    private Task<int> ResetBulkAsync()
        => DbAsync(async db =>
        {
            db.Database.SetCommandTimeout(600);
            await db.Database.ExecuteSqlRawAsync("DELETE FROM [InventoryMovements] WHERE [CreatedBy] = 'measure'");
            await db.Database.ExecuteSqlRawAsync("DELETE FROM [InventoryBalances] WHERE [ProductId] >= 1000000");
            return 0;
        });
}
