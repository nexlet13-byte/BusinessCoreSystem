using BusinessCore.Application.Abstractions;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Inventory;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>在庫の台帳（受払と移動平均）の確認。</summary>
public class InventoryLedgerTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private static readonly DateOnly Day = new(2027, 5, 10);

    private static InventoryMovementRequest Request(int productId, int warehouseId, string document, InventoryMovementKind kind = InventoryMovementKind.Opening)
        => new(kind, Day, productId, warehouseId, document, 1);

    /// <summary>台帳の操作を、トランザクションの中で行って保存する（業務のサービスと同じ形）。</summary>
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

    /// <summary>結果のない台帳の操作を、トランザクションの中で行って保存する。</summary>
    private async Task InTransactionAsync(Func<IInventoryLedger, CancellationToken, Task> action)
        => await InTransactionAsync<int>(async (ledger, ct) =>
        {
            await action(ledger, ct);
            return 0;
        });

    private Task<(decimal Quantity, decimal Amount)> BalanceAsync(int productId, int warehouseId)
        => DbAsync(async db =>
        {
            var row = await db.InventoryBalances.AsNoTracking().SingleOrDefaultAsync(b => b.ProductId == productId && b.WarehouseId == warehouseId && b.LotId == 0);
            return row is null ? (0m, 0m) : (row.Quantity, row.Amount);
        });

    [Fact]
    public async Task 移動平均で払い出す_10個100円と10個120円から15個で1650円_残りは5個550円()
    {
        var product = await StockProductIdAsync("T-LG-A");
        var warehouse = await WarehouseIdAsync("T-LG-W1");
        await InTransactionAsync(async (ledger, ct) =>
        {
            await ledger.ReceiveAsync(Request(product, warehouse, "IO10000001"), 10, 1000, ct);
            await ledger.ReceiveAsync(Request(product, warehouse, "IO10000002"), 10, 1200, ct);
            return 0;
        });
        Assert.Equal((20m, 2200m), await BalanceAsync(product, warehouse));

        var cost = await InTransactionAsync((ledger, ct) => ledger.IssueAsync(Request(product, warehouse, "SL10000001", InventoryMovementKind.OpeningCancel), 15, ct));

        Assert.Equal(1650m, cost);
        Assert.Equal((5m, 550m), await BalanceAsync(product, warehouse));
        var movements = await DbAsync(db => db.InventoryMovements.AsNoTracking().Where(m => m.ProductId == product && m.WarehouseId == warehouse).OrderBy(m => m.Id).ToListAsync());
        Assert.Equal([10m, 10m, -15m], movements.Select(m => m.Quantity));
        Assert.Equal([1000m, 1200m, -1650m], movements.Select(m => m.Amount));
        Assert.Equal((5m, 550m), (movements.Sum(m => m.Quantity), movements.Sum(m => m.Amount)));
    }

    [Fact]
    public async Task 端数は四捨五入し_1000円3個を1個ずつ払い出すと合計がちょうど1000円になる()
    {
        var product = await StockProductIdAsync("T-LG-B");
        var warehouse = await WarehouseIdAsync("T-LG-W1");
        await InTransactionAsync(async (ledger, ct) =>
        {
            await ledger.ReceiveAsync(Request(product, warehouse, "IO10000003"), 3, 1000, ct);
            return 0;
        });

        var costs = new List<decimal>();
        for (var i = 0; i < 3; i++)
        {
            costs.Add(await InTransactionAsync((ledger, ct) => ledger.IssueAsync(Request(product, warehouse, "SL10000002", InventoryMovementKind.OpeningCancel), 1, ct)));
        }

        Assert.Equal([333m, 334m, 333m], costs);
        Assert.Equal(1000m, costs.Sum());
        Assert.Equal((0m, 0m), await BalanceAsync(product, warehouse));
    }

    [Fact]
    public async Task 在庫が足りないと断り_在庫も受払も変わらない()
    {
        var product = await StockProductIdAsync("T-LG-C");
        var warehouse = await WarehouseIdAsync("T-LG-W1");
        await InTransactionAsync(async (ledger, ct) =>
        {
            await ledger.ReceiveAsync(Request(product, warehouse, "IO10000004"), 2, 500, ct);
            return 0;
        });

        var ex = await Assert.ThrowsAsync<DomainException>(
            () => InTransactionAsync((ledger, ct) => ledger.IssueAsync(Request(product, warehouse, "SL10000003", InventoryMovementKind.OpeningCancel), 2.00001m, ct)));
        Assert.Contains("在庫が足りません", ex.Message, StringComparison.Ordinal);
        // 在庫のない倉庫からの払出も断る。
        var other = await WarehouseIdAsync("T-LG-W2");
        await Assert.ThrowsAsync<DomainException>(
            () => InTransactionAsync((ledger, ct) => ledger.IssueAsync(Request(product, other, "SL10000004", InventoryMovementKind.OpeningCancel), 1, ct)));
        await Assert.ThrowsAsync<DomainException>(
            () => InTransactionAsync((ledger, ct) => ledger.IssueAsync(Request(product, warehouse, "SL10000005", InventoryMovementKind.OpeningCancel), 0, ct)));

        Assert.Equal((2m, 500m), await BalanceAsync(product, warehouse));
        Assert.Equal(1, await DbAsync(db => db.InventoryMovements.CountAsync(m => m.ProductId == product)));
    }

    [Fact]
    public async Task 倉庫ごとに別の在庫として持つ()
    {
        var product = await StockProductIdAsync("T-LG-D");
        var first = await WarehouseIdAsync("T-LG-W1");
        var second = await WarehouseIdAsync("T-LG-W2");
        await InTransactionAsync(async (ledger, ct) =>
        {
            await ledger.ReceiveAsync(Request(product, first, "IO10000005"), 4, 400, ct);
            await ledger.ReceiveAsync(Request(product, second, "IO10000006"), 6, 1200, ct);
            return 0;
        });

        await InTransactionAsync((ledger, ct) => ledger.IssueAsync(Request(product, first, "SL10000006", InventoryMovementKind.OpeningCancel), 4, ct));

        Assert.Equal((0m, 0m), await BalanceAsync(product, first));
        Assert.Equal((6m, 1200m), await BalanceAsync(product, second));
    }

    [Fact]
    public async Task 入庫を打ち消すと_そのままの数量と評価額を引き_釣り合いがとれないと断る()
    {
        var product = await StockProductIdAsync("T-LG-E");
        var warehouse = await WarehouseIdAsync("T-LG-W1");
        await InTransactionAsync(async (ledger, ct) =>
        {
            await ledger.ReceiveAsync(Request(product, warehouse, "IO10000007"), 10, 1000, ct);
            await ledger.ReceiveAsync(Request(product, warehouse, "IO10000008"), 10, 3000, ct);
            return 0;
        });

        // 数量だけ全量で評価額が残る、在庫を超える、評価額を超える、は断る。
        foreach (var (quantity, amount) in new[] { (20m, 1000m), (21m, 1m), (21m, 4000m), (1m, 4001m) })
        {
            await Assert.ThrowsAsync<DomainException>(
                () => InTransactionAsync((ledger, ct) => ledger.RemoveAsync(Request(product, warehouse, "IO10000009", InventoryMovementKind.OpeningCancel), quantity, amount, ct)));
        }

        Assert.Equal((20m, 4000m), await BalanceAsync(product, warehouse));
        await InTransactionAsync((ledger, ct) => ledger.RemoveAsync(Request(product, warehouse, "IO10000007", InventoryMovementKind.OpeningCancel), 10, 1000, ct));
        Assert.Equal((10m, 3000m), await BalanceAsync(product, warehouse));
        await InTransactionAsync((ledger, ct) => ledger.RemoveAsync(Request(product, warehouse, "IO10000008", InventoryMovementKind.OpeningCancel), 10, 3000, ct));
        Assert.Equal((0m, 0m), await BalanceAsync(product, warehouse));
    }

    [Fact]
    public async Task 同時に払い出しても_在庫を超えて払い出さず_払出額の合計は評価額に一致する()
    {
        var product = await StockProductIdAsync("T-LG-F");
        var warehouse = await WarehouseIdAsync("T-LG-W1");
        await InTransactionAsync(async (ledger, ct) =>
        {
            await ledger.ReceiveAsync(Request(product, warehouse, "IO10000010"), 5, 1001, ct);
            return 0;
        });

        // 5個の在庫に、8つの処理が1個ずつ同時に払出を試みる。ちょうど5つが成功し、残りは在庫不足になる。
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(async i =>
        {
            try
            {
                return (Ok: true, Cost: await InTransactionAsync((ledger, ct) => ledger.IssueAsync(Request(product, warehouse, $"SL2000000{i}", InventoryMovementKind.OpeningCancel), 1, ct)));
            }
            catch (DomainException)
            {
                return (Ok: false, Cost: 0m);
            }
        }));

        Assert.Equal(5, results.Count(r => r.Ok));
        Assert.Equal(1001m, results.Sum(r => r.Cost));
        Assert.Equal((0m, 0m), await BalanceAsync(product, warehouse));
        var movements = await DbAsync(db => db.InventoryMovements.AsNoTracking().Where(m => m.ProductId == product).ToListAsync());
        Assert.Equal(6, movements.Count);
        Assert.Equal(0m, movements.Sum(m => m.Quantity));
        Assert.Equal(0m, movements.Sum(m => m.Amount));
    }

    [Fact]
    public async Task 数量や評価額の誤りは断る()
    {
        var product = await StockProductIdAsync("T-LG-G");
        var warehouse = await WarehouseIdAsync("T-LG-W1");
        foreach (var (quantity, amount) in new[] { (0m, 100m), (-1m, 100m), (1m, -1m), (1m, 100.5m), (1.000001m, 100m) })
        {
            await Assert.ThrowsAsync<DomainException>(
                () => InTransactionAsync((ledger, ct) => ledger.ReceiveAsync(Request(product, warehouse, "IO10000011"), quantity, amount, ct)));
            await Assert.ThrowsAsync<DomainException>(
                () => InTransactionAsync((ledger, ct) => ledger.RemoveAsync(Request(product, warehouse, "IO10000011"), quantity, amount, ct)));
        }
    }

    [Fact]
    public async Task 小数5桁までの数量が丸められず_残高は受払の合計と一致し_全量を払い出せる()
    {
        var product = await StockProductIdAsync("T-LG-H");
        var warehouse = await WarehouseIdAsync("T-LG-W1");
        await InTransactionAsync(async (ledger, ct) =>
        {
            await ledger.ReceiveAsync(Request(product, warehouse, "IO10000012"), 1.23456m, 1000, ct);
            await ledger.ReceiveAsync(Request(product, warehouse, "IO10000013"), 0.00001m, 0, ct);
            return 0;
        });

        Assert.Equal((1.23457m, 1000m), await BalanceAsync(product, warehouse));
        var movementQuantity = await DbAsync(db => db.InventoryMovements.Where(m => m.ProductId == product && m.WarehouseId == warehouse).SumAsync(m => m.Quantity));
        Assert.Equal(1.23457m, movementQuantity);

        // 小数の数量の一部を払い出し、残りを全量で払い出すと、在庫がちょうど0になる。
        var first = await InTransactionAsync((ledger, ct) => ledger.IssueAsync(Request(product, warehouse, "SL10000020", InventoryMovementKind.OpeningCancel), 0.5m, ct));
        Assert.Equal(405m, first);
        var rest = await InTransactionAsync((ledger, ct) => ledger.IssueAsync(Request(product, warehouse, "SL10000021", InventoryMovementKind.OpeningCancel), 0.73457m, ct));
        Assert.Equal(595m, rest);
        Assert.Equal((0m, 0m), await BalanceAsync(product, warehouse));
    }

    [Fact]
    public async Task 評価額0円の入庫が残っていても_ほかの入庫の打ち消しは通る()
    {
        var product = await StockProductIdAsync("T-LG-I");
        var warehouse = await WarehouseIdAsync("T-LG-W1");
        await InTransactionAsync(async (ledger, ct) =>
        {
            await ledger.ReceiveAsync(Request(product, warehouse, "IO10000014"), 10, 0, ct);
            await ledger.ReceiveAsync(Request(product, warehouse, "IO10000015"), 5, 500, ct);
            return 0;
        });

        await InTransactionAsync((ledger, ct) => ledger.RemoveAsync(Request(product, warehouse, "IO10000015", InventoryMovementKind.OpeningCancel), 5, 500, ct));
        Assert.Equal((10m, 0m), await BalanceAsync(product, warehouse));
    }
}
