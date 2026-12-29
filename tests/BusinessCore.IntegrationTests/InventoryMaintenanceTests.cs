using System.Net;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Inventory;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Inventory;
using BusinessCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>在庫の照合（受払の合計・「商品」勘定との突き合わせ）と、受払からの作り直し。</summary>
public class InventoryMaintenanceTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private DateOnly Today => Factory.Services.GetRequiredService<TimeProvider>().Today();

    private Task<InventoryCheck> CheckAsync() => WithAsync(sp => sp.GetRequiredService<IInventoryMaintenance>().CheckAsync());

    private Task<InventoryRebuildResult> RebuildAsync() => WithAsync(sp => sp.GetRequiredService<IInventoryMaintenance>().RebuildAsync());

    private Task<int> SqlAsync(string sql) => DbAsync(async db => await db.Database.ExecuteSqlRawAsync(sql));

    /// <summary>開始在庫（在庫・受払・仕訳）を登録する。</summary>
    private async Task RegisterAsync(int warehouseId, params (int ProductId, decimal Quantity, decimal Amount)[] lines)
        => await WithAsync(sp => sp.GetRequiredService<InventoryOpeningService>().CreateAsync(new InventoryOpeningInput
        {
            SubmissionToken = Guid.NewGuid(), WarehouseId = warehouseId, OpeningDate = Today, Note = "照合のテスト",
            Lines = lines.Select(l => new InventoryOpeningLineInput { ProductId = l.ProductId, Quantity = l.Quantity, Amount = l.Amount }).ToList(),
        }));

    /// <summary>受払と在庫を足した（開始在庫を登録した）あとの、在庫と受払の組み合わせ。</summary>
    private async Task<(int Warehouse, int A, int B)> SeedAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..5];
        var warehouse = await WarehouseIdAsync($"T-M{suffix}");
        var a = await StockProductIdAsync($"T-MA{suffix}");
        var b = await StockProductIdAsync($"T-MB{suffix}");
        await RegisterAsync(warehouse, (a, 10, 1_000), (b, 2.5m, 700));
        return (warehouse, a, b);
    }

    private async Task<List<(int ProductId, decimal Quantity, decimal Amount)>> BalancesAsync(params int[] productIds)
        => (await DbAsync(db => db.InventoryBalances.AsNoTracking().Where(x => productIds.Contains(x.ProductId)).OrderBy(x => x.ProductId).ToListAsync()))
            .Select(x => (x.ProductId, x.Quantity, x.Amount)).ToList();

    [Fact]
    public async Task 業務の操作で作った在庫は受払の合計と一致し_商品勘定の差も増えない()
    {
        var before = await CheckAsync();
        var seed = await SeedAsync();
        var after = await CheckAsync();

        Assert.Equal(0, after.MismatchCount);
        Assert.Empty(after.Mismatches);
        Assert.Equal(before.BalanceRows + 2, after.BalanceRows);
        Assert.Equal(before.BalanceAmount + 1_700, after.BalanceAmount);
        Assert.Equal(before.LedgerAmount + 1_700, after.LedgerAmount);
        Assert.Equal(before.AccountDifference, after.AccountDifference);
        Assert.Equal(0, after.PendingCost);
        Assert.Empty(await Factory.InventoryMismatchesAsync());
        Assert.NotEqual(0, seed.Warehouse);
    }

    [Fact]
    public async Task 照合は数量の違い_行の欠け_受払のない行を一覧にし_何も変えない()
    {
        var seed = await SeedAsync();
        var other = await StockProductIdAsync($"T-MC{Guid.NewGuid():N}"[..10]);
        var amountOnly = await StockProductIdAsync($"T-MD{Guid.NewGuid():N}"[..10]);
        await RegisterAsync(seed.Warehouse, (amountOnly, 4, 400));
        var baseline = (await CheckAsync()).MismatchCount;

        await SqlAsync($"UPDATE [InventoryBalances] SET [Quantity] = [Quantity] + 1 WHERE [ProductId] = {seed.A}");
        await SqlAsync($"DELETE FROM [InventoryBalances] WHERE [ProductId] = {seed.B}");
        await SqlAsync($"INSERT INTO [InventoryBalances] ([ProductId], [WarehouseId], [LotId], [Quantity], [Amount]) VALUES ({other}, {seed.Warehouse}, 0, 3, 90)");
        await SqlAsync($"UPDATE [InventoryBalances] SET [Amount] = [Amount] + 5 WHERE [ProductId] = {amountOnly}");

        var check = await CheckAsync();
        Assert.Equal(baseline + 4, check.MismatchCount);
        var amount = Assert.Single(check.Mismatches, m => m.ProductCode.StartsWith("T-MD", StringComparison.Ordinal));
        Assert.Equal((4m, 405m, 4m, 400m), (amount.BalanceQuantity, amount.BalanceAmount, amount.MovementQuantity, amount.MovementAmount));
        var changed = Assert.Single(check.Mismatches, m => m.ProductCode.StartsWith("T-MA", StringComparison.Ordinal));
        Assert.Equal((11m, 1_000m, 10m, 1_000m), (changed.BalanceQuantity, changed.BalanceAmount, changed.MovementQuantity, changed.MovementAmount));
        Assert.StartsWith("在庫商品T-MA", changed.ProductName, StringComparison.Ordinal);
        var lost = Assert.Single(check.Mismatches, m => m.ProductCode.StartsWith("T-MB", StringComparison.Ordinal));
        Assert.Equal((0m, 0m, 2.5m, 700m), (lost.BalanceQuantity, lost.BalanceAmount, lost.MovementQuantity, lost.MovementAmount));
        var extra = Assert.Single(check.Mismatches, m => m.ProductCode.StartsWith("T-MC", StringComparison.Ordinal));
        Assert.Equal((3m, 90m, 0m, 0m), (extra.BalanceQuantity, extra.BalanceAmount, extra.MovementQuantity, extra.MovementAmount));
        Assert.Equal(4, (await Factory.InventoryMismatchesAsync()).Count - baseline);

        // 照合は何も変えない。
        Assert.Equal(baseline + 4, (await CheckAsync()).MismatchCount);
        await RebuildAsync();
    }

    [Fact]
    public async Task 作り直すと在庫が受払の合計と一致し_受払と仕訳は変わらない()
    {
        var seed = await SeedAsync();
        await SqlAsync($"UPDATE [InventoryBalances] SET [Quantity] = [Quantity] + 1 WHERE [ProductId] = {seed.A}");
        await SqlAsync($"DELETE FROM [InventoryBalances] WHERE [ProductId] = {seed.B}");
        var movements = await DbAsync(db => db.InventoryMovements.CountAsync());
        var journals = await DbAsync(db => db.JournalEntries.CountAsync());
        var mismatches = (await CheckAsync()).MismatchCount;

        var result = await RebuildAsync();

        Assert.Equal(mismatches, result.Fixed);
        Assert.Equal([(seed.A, 10m, 1_000m), (seed.B, 2.5m, 700m)], await BalancesAsync(seed.A, seed.B));
        var check = await CheckAsync();
        Assert.Equal(0, check.MismatchCount);
        Assert.Equal(result.RowsAfter, check.BalanceRows);
        Assert.Empty(await Factory.InventoryMismatchesAsync());
        Assert.Equal(movements, await DbAsync(db => db.InventoryMovements.CountAsync()));
        Assert.Equal(journals, await DbAsync(db => db.JournalEntries.CountAsync()));
    }

    [Fact]
    public async Task 作り直しは数量も評価額も0の組の行を作らず_受払のない行を消す()
    {
        var seed = await SeedAsync();
        // 開始在庫を取り消すと、受払の合計は0になる（在庫の行は0のまま残る）。
        var opening = await DbAsync(db => db.InventoryOpenings.AsNoTracking().OrderByDescending(o => o.Id).Select(o => new { o.Id, o.RowVersion }).FirstAsync());
        await WithAsync(async sp =>
        {
            await sp.GetRequiredService<InventoryOpeningService>().CancelAsync(opening.Id, Convert.ToBase64String(opening.RowVersion));
            return 0;
        });
        Assert.Empty(await Factory.InventoryMismatchesAsync());
        var rowsBefore = (await CheckAsync()).BalanceRows;

        var result = await RebuildAsync();

        Assert.Empty(await BalancesAsync(seed.A, seed.B));
        Assert.True(result.RowsAfter <= rowsBefore);
        Assert.Equal(0, result.Fixed);
        Assert.Empty(await Factory.InventoryMismatchesAsync());
    }

    [Fact]
    public async Task 商品勘定と在庫の評価額の差は_仕訳だけを直接足すと出て_在庫の作り直しでは直らない()
    {
        await SeedAsync();
        var before = await CheckAsync();
        await DbAsync(async db =>
        {
            var accounts = await db.Accounts.Where(a => a.Code == SystemAccountCodes.Merchandise || a.Code == SystemAccountCodes.OpeningBalance).ToDictionaryAsync(a => a.Code, a => a.Id);
            db.JournalEntries.Add(JournalEntry.Create(
                JournalSourceType.InventoryOpening, $"TM{Guid.NewGuid():N}"[..10], Today, "商品勘定だけを動かすテスト",
                [JournalLine.OfDebit(accounts[SystemAccountCodes.Merchandise], 777), JournalLine.OfCredit(accounts[SystemAccountCodes.OpeningBalance], 777)]));
            // 貸方（減らす側）も差に効く。
            db.JournalEntries.Add(JournalEntry.Create(
                JournalSourceType.InventoryOpening, $"TN{Guid.NewGuid():N}"[..10], Today, "商品勘定を減らすテスト",
                [JournalLine.OfDebit(accounts[SystemAccountCodes.OpeningBalance], 300), JournalLine.OfCredit(accounts[SystemAccountCodes.Merchandise], 300)]));
            return await db.SaveChangesAsync();
        });

        var check = await CheckAsync();
        Assert.Equal(before.AccountDifference + 477, check.AccountDifference);
        Assert.False(check.IsAccountMatched);
        Assert.False(check.IsMatched);

        // 受払は合っているので、画面は「一致しています」とは出さず、勘定の差を知らせる。
        var admin = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await admin.DemoLoginAsync("admin@demo.local");
        var (html, _) = await admin.GetFormAsync("/MonthlyBalanceRebuild");
        Assert.DoesNotContain("在庫は受払の合計と一致し", html, StringComparison.Ordinal);
        Assert.Contains("「商品」勘定の残高が、在庫の評価額と検収待ちの原価の合計と", html, StringComparison.Ordinal);

        await RebuildAsync();
        Assert.Equal(before.AccountDifference + 477, (await CheckAsync()).AccountDifference);
    }

    [Fact]
    public async Task 受払の合計がマイナスになるときは作り直さずエラーにし_在庫は変わらない()
    {
        var seed = await SeedAsync();
        var movement = await DbAsync(db => db.InventoryMovements.AsNoTracking().FirstAsync(m => m.ProductId == seed.A));
        await SqlAsync(
            $"INSERT INTO [InventoryMovements] ([MovementDate], [ProductId], [WarehouseId], [LotId], [Kind], [Quantity], [Amount], [DocumentNumber], [LineNo], [CreatedAt], [CreatedBy], [UpdatedAt], [UpdatedBy]) " +
            $"SELECT [MovementDate], [ProductId], [WarehouseId], [LotId], [Kind], -20, -2000, 'TESTNEG', 1, [CreatedAt], [CreatedBy], [UpdatedAt], [UpdatedBy] FROM [InventoryMovements] WHERE [Id] = {movement.Id}");
        try
        {
            var ex = await Assert.ThrowsAnyAsync<DomainException>(RebuildAsync);
            Assert.Contains("在庫を作り直せません", ex.Message, StringComparison.Ordinal);
            Assert.Equal([(seed.A, 10m, 1_000m), (seed.B, 2.5m, 700m)], await BalancesAsync(seed.A, seed.B));
        }
        finally
        {
            await SqlAsync("DELETE FROM [InventoryMovements] WHERE [DocumentNumber] = 'TESTNEG'");
        }

        await RebuildAsync();
        Assert.Empty(await Factory.InventoryMismatchesAsync());
    }

    [Fact]
    public async Task 在庫を動かす処理が終わらないときは作り直せずエラーになり_在庫は変わらない()
    {
        var seed = await SeedAsync();
        await SqlAsync($"UPDATE [InventoryBalances] SET [Quantity] = [Quantity] + 1 WHERE [ProductId] = {seed.A}");
        MonthlyBalanceLock.ExclusiveTimeoutMilliseconds = 500;
        try
        {
            await using var connection = new SqlConnection(Factory.ConnectionString);
            await connection.OpenAsync();
            await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
            await using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "DECLARE @r int; EXEC @r = sp_getapplock 'MonthlyBalances', 'Shared', 'Transaction', 0; IF @r < 0 THROW 50000, 'lock failed', 1;";
                await command.ExecuteNonQueryAsync();
            }

            var ex = await Assert.ThrowsAnyAsync<DomainException>(RebuildAsync);
            Assert.Contains("作り直せません", ex.Message, StringComparison.Ordinal);
            await transaction.RollbackAsync();
        }
        finally
        {
            MonthlyBalanceLock.ResetTimeouts();
        }

        Assert.Equal(11m, (await BalancesAsync(seed.A)).Single().Quantity);
        await RebuildAsync();
        Assert.Empty(await Factory.InventoryMismatchesAsync());
    }

    /// <summary>別の接続で、トランザクションの中でアプリケーションロックを取って返す（コミットか巻き戻すまで持ち続ける）。</summary>
    /// <param name="mode">Shared か Exclusive。</param>
    private async Task<SqlTransaction> HoldLockAsync(string mode)
    {
        var connection = new SqlConnection(Factory.ConnectionString);
        await connection.OpenAsync();
        var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"DECLARE @r int; EXEC @r = sp_getapplock 'MonthlyBalances', '{mode}', 'Transaction', 0; IF @r < 0 THROW 50000, 'lock failed', 1;";
        await command.ExecuteNonQueryAsync();
        return transaction;
    }

    [Fact]
    public async Task 作り直し中は開始在庫の登録も取消も待たされ_待ちきれなければ再計算中のエラーになり何も残らない()
    {
        var warehouse = await WarehouseIdAsync($"T-M{Guid.NewGuid():N}"[..8]);
        var product = await StockProductIdAsync($"T-ML{Guid.NewGuid():N}"[..10]);
        var (_, a, _) = await SeedAsync();
        var openingId = await DbAsync(db => db.InventoryOpenings.AsNoTracking().OrderByDescending(o => o.Id).Select(o => o.Id).FirstAsync());
        var rowVersion = Convert.ToBase64String(await DbAsync(db => db.InventoryOpenings.AsNoTracking().Where(o => o.Id == openingId).Select(o => o.RowVersion).SingleAsync()));
        var movementsBefore = await DbAsync(db => db.InventoryMovements.CountAsync());
        MonthlyBalanceLock.SharedTimeoutMilliseconds = 500;
        try
        {
            await using var rebuilding = await HoldLockAsync("Exclusive");
            var register = await Assert.ThrowsAnyAsync<DomainException>(() => RegisterAsync(warehouse, (product, 1, 100)));
            Assert.Contains("再計算中", register.Message, StringComparison.Ordinal);
            var cancel = await Assert.ThrowsAnyAsync<DomainException>(() => WithAsync(async sp =>
            {
                await sp.GetRequiredService<InventoryOpeningService>().CancelAsync(openingId, rowVersion);
                return 0;
            }));
            Assert.Contains("再計算中", cancel.Message, StringComparison.Ordinal);
            await rebuilding.RollbackAsync();
        }
        finally
        {
            MonthlyBalanceLock.ResetTimeouts();
        }

        // 登録も取消も、在庫と受払に何も残していない。
        Assert.Empty(await BalancesAsync(product));
        Assert.Equal(movementsBefore, await DbAsync(db => db.InventoryMovements.CountAsync()));
        Assert.Equal(10m, (await BalancesAsync(a)).Single().Quantity);
        Assert.Empty(await Factory.InventoryMismatchesAsync());
    }

    [Fact]
    public async Task 作り直しと開始在庫の登録が同時に走っても_在庫は受払の合計と一致する()
    {
        var warehouse = await WarehouseIdAsync($"T-M{Guid.NewGuid():N}"[..8]);
        var products = new List<int>();
        for (var i = 0; i < 10; i++)
        {
            products.Add(await StockProductIdAsync($"T-MP{Guid.NewGuid():N}"[..10]));
        }

        using var cts = new CancellationTokenSource();
        var rebuilds = Task.Run(async () =>
        {
            var count = 0;
            while (!cts.IsCancellationRequested)
            {
                await RebuildAsync();
                count++;
            }

            return count;
        });

        // 作り直しの最中に、開始在庫を登録し続ける。登録は作り直しを待つだけで、失敗しない（待ち時間は25秒）。
        await Task.WhenAll(products.Select((product, i) => Task.Run(() => RegisterAsync(warehouse, (product, i + 1, (i + 1) * 100)))));
        await cts.CancelAsync();
        Assert.True(await rebuilds > 0);

        Assert.Equal(10, (await BalancesAsync([.. products])).Count);
        await RebuildAsync();
        Assert.Equal(products.Select((p, i) => (p, (decimal)(i + 1), (decimal)((i + 1) * 100))).OrderBy(x => x.p).ToList(), await BalancesAsync([.. products]));
        Assert.Empty(await Factory.InventoryMismatchesAsync());
    }

    [Fact]
    public async Task 数量の合計が0なのに金額が残る組があるときも作り直さずエラーにし_在庫は変わらない()
    {
        var seed = await SeedAsync();
        var movement = await DbAsync(db => db.InventoryMovements.AsNoTracking().FirstAsync(m => m.ProductId == seed.B));
        // 受払の合計は 数量 2.5 − 2.5 = 0、金額 700 − 600 = 100 になる。
        await SqlAsync(
            $"INSERT INTO [InventoryMovements] ([MovementDate], [ProductId], [WarehouseId], [LotId], [Kind], [Quantity], [Amount], [DocumentNumber], [LineNo], [CreatedAt], [CreatedBy], [UpdatedAt], [UpdatedBy]) " +
            $"SELECT [MovementDate], [ProductId], [WarehouseId], [LotId], [Kind], -2.5, -600, 'TESTRES', 1, [CreatedAt], [CreatedBy], [UpdatedAt], [UpdatedBy] FROM [InventoryMovements] WHERE [Id] = {movement.Id}");
        try
        {
            var ex = await Assert.ThrowsAnyAsync<DomainException>(RebuildAsync);
            Assert.Contains("在庫を作り直せません", ex.Message, StringComparison.Ordinal);
            Assert.Equal([(seed.A, 10m, 1_000m), (seed.B, 2.5m, 700m)], await BalancesAsync(seed.A, seed.B));
        }
        finally
        {
            await SqlAsync("DELETE FROM [InventoryMovements] WHERE [DocumentNumber] = 'TESTRES'");
        }

        await RebuildAsync();
        Assert.Empty(await Factory.InventoryMismatchesAsync());
    }

    [Fact]
    public async Task ロットごとに照合し作り直す_評価額が0円の在庫の行も作る()
    {
        var warehouse = await WarehouseIdAsync($"T-M{Guid.NewGuid():N}"[..8]);
        var product = await StockProductIdAsync($"T-MQ{Guid.NewGuid():N}"[..10]);
        // 同じ商品・倉庫で、ロットなし（0）、ロット 5、評価額が0円の在庫（ロット 6）。
        await DbAsync(async db =>
        {
            foreach (var (lot, quantity, amount) in new[] { (0, 4m, 400m), (5, 3m, 300m), (6, 7m, 0m) })
            {
                db.InventoryMovements.Add(new InventoryMovement
                {
                    MovementDate = Today, ProductId = product, WarehouseId = warehouse, LotId = lot, Kind = InventoryMovementKind.Opening,
                    Quantity = quantity, Amount = amount, DocumentNumber = "IO90000001", LineNo = lot + 1,
                });
                db.InventoryBalances.Add(new InventoryBalance { ProductId = product, WarehouseId = warehouse, LotId = lot, Quantity = quantity, Amount = amount });
            }

            return await db.SaveChangesAsync();
        });
        Assert.Empty(await Factory.InventoryMismatchesAsync());

        // ロット 5 の在庫を直接ずらし、ロット 6 の行を消す。ロットなしは合っている。
        await SqlAsync($"UPDATE [InventoryBalances] SET [Quantity] = 99 WHERE [ProductId] = {product} AND [LotId] = 5");
        await SqlAsync($"DELETE FROM [InventoryBalances] WHERE [ProductId] = {product} AND [LotId] = 6");
        var check = await CheckAsync();
        Assert.Equal([5, 6], check.Mismatches.Where(m => m.ProductCode.StartsWith("T-MQ", StringComparison.Ordinal)).Select(m => m.LotId).Order().ToList());

        await RebuildAsync();
        var rows = await DbAsync(db => db.InventoryBalances.AsNoTracking().Where(b => b.ProductId == product).OrderBy(b => b.LotId).ToListAsync());
        Assert.Equal([(0, 4m, 400m), (5, 3m, 300m), (6, 7m, 0m)], rows.Select(r => (r.LotId, r.Quantity, r.Amount)));
        Assert.Empty(await Factory.InventoryMismatchesAsync());
    }

    [Fact]
    public async Task 管理者以外は在庫の作り直しを実行できない()
    {
        var seed = await SeedAsync();
        await SqlAsync($"UPDATE [InventoryBalances] SET [Quantity] = [Quantity] + 1 WHERE [ProductId] = {seed.A}");
        var sales = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await sales.DemoLoginAsync("sales@demo.local");
        var (_, token) = await sales.GetFormAsync("/");

        var response = await sales.PostFormAsync("/MonthlyBalanceRebuild/RebuildInventory", token, new Dictionary<string, string>());

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(11m, (await BalancesAsync(seed.A)).Single().Quantity);
        await RebuildAsync();
    }

    [Fact]
    public async Task 画面は在庫の照合を出し_作り直しで直る_管理者以外は使えない()
    {
        var seed = await SeedAsync();
        await SqlAsync($"UPDATE [InventoryBalances] SET [Quantity] = [Quantity] + 1 WHERE [ProductId] = {seed.A}");
        var admin = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await admin.DemoLoginAsync("admin@demo.local");

        var (html, token) = await admin.GetFormAsync("/MonthlyBalanceRebuild");
        Assert.Contains("id=\"inventory-check\"", html, StringComparison.Ordinal);
        Assert.Contains("受払の合計と食い違う行", html, StringComparison.Ordinal);
        Assert.Contains("T-MA", html, StringComparison.Ordinal);
        Assert.Contains("「商品」勘定の残高", html, StringComparison.Ordinal);
        Assert.Contains("action=\"/MonthlyBalanceRebuild/RebuildInventory\"", html, StringComparison.Ordinal);

        var response = await admin.PostFormAsync("/MonthlyBalanceRebuild/RebuildInventory", token, new Dictionary<string, string>());
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Empty(await Factory.InventoryMismatchesAsync());
        var (after, _) = await admin.GetFormAsync("/MonthlyBalanceRebuild");
        Assert.DoesNotContain("T-MA", after, StringComparison.Ordinal);

        var sales = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await sales.DemoLoginAsync("sales@demo.local");
        var denied = await sales.GetAsync("/MonthlyBalanceRebuild");
        Assert.True(denied.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Redirect);
        Assert.DoesNotContain("inventory-check", await denied.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }
}
