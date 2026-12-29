using System.Data.Common;
using System.Reflection;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Inventory;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Sales;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace BusinessCore.Infrastructure.Persistence;

/// <summary>
/// 在庫の保守の実装。受払との照合は docs/sql/check-inventory.sql（埋め込みリソース）、
/// 作り直しは、月次残高の作り直しと同じ排他ロックを取ってから、在庫を全部消して受払から入れ直す。
/// </summary>
/// <param name="db">データベース。</param>
/// <param name="currentUser">ログインユーザー（作り直しの記録に使う）。</param>
/// <param name="logger">ログ。</param>
public sealed partial class InventoryMaintenance(BusinessCoreDbContext db, ICurrentUser currentUser, ILogger<InventoryMaintenance> logger) : IInventoryMaintenance
{
    /// <summary>画面に出す食い違いの最大の行数。</summary>
    private const int DisplayLimit = 200;

    /// <summary>作り直しの待ち時間（秒）。</summary>
    private const int CommandTimeoutSeconds = 600;

    /// <summary>受払の合計から、在庫の行を作る（空のテーブルに対して）。数量も評価額も 0 の組は作らない（在庫がない状態と同じ）。</summary>
    private const string RebuildSql = """
        INSERT INTO [InventoryBalances] ([ProductId], [WarehouseId], [LotId], [Quantity], [Amount])
        SELECT [ProductId], [WarehouseId], [LotId], SUM([Quantity]), SUM([Amount])
        FROM [InventoryMovements]
        GROUP BY [ProductId], [WarehouseId], [LotId]
        HAVING SUM([Quantity]) <> 0 OR SUM([Amount]) <> 0
        ORDER BY [ProductId], [WarehouseId], [LotId];
        """;

    /// <summary>照合の SQL の1行（列名は SQL の別名）。</summary>
    /// <param name="ProductId">商品の Id。</param>
    /// <param name="WarehouseId">倉庫の Id。</param>
    /// <param name="LotId">ロットの Id。</param>
    /// <param name="BalanceQuantity">在庫の数量。</param>
    /// <param name="BalanceAmount">在庫の評価額。</param>
    /// <param name="MovementQuantity">受払の数量の合計。</param>
    /// <param name="MovementAmount">受払の金額の合計。</param>
    private sealed record CheckRow(int ProductId, int WarehouseId, int LotId, decimal BalanceQuantity, decimal BalanceAmount, decimal MovementQuantity, decimal MovementAmount);

    /// <inheritdoc/>
    public async Task<InventoryCheck> CheckAsync(CancellationToken ct = default)
    {
        var originalTimeout = db.Database.GetCommandTimeout();
        db.Database.SetCommandTimeout(CommandTimeoutSeconds);
        try
        {
            var (count, first) = await ReadCheckAsync(DisplayLimit, ct);
            var products = await db.Products.AsNoTracking().Select(p => new { p.Id, p.Code, p.Name }).ToDictionaryAsync(p => p.Id, ct);
            var warehouses = await db.Warehouses.AsNoTracking().Select(w => new { w.Id, w.Code, w.Name }).ToDictionaryAsync(w => w.Id, ct);
            var mismatches = first.Select(r =>
            {
                var product = products.GetValueOrDefault(r.ProductId);
                var warehouse = warehouses.GetValueOrDefault(r.WarehouseId);
                return new InventoryMismatch(
                    product?.Code ?? $"(商品 {r.ProductId})", product?.Name ?? string.Empty, warehouse?.Code ?? $"(倉庫 {r.WarehouseId})", warehouse?.Name ?? string.Empty,
                    r.LotId, r.BalanceQuantity, r.BalanceAmount, r.MovementQuantity, r.MovementAmount);
            }).ToList();

            var rows = await db.InventoryBalances.CountAsync(ct);
            var balanceAmount = await db.InventoryBalances.SumAsync(b => (decimal?)b.Amount, ct) ?? 0;
            var ledger = await db.JournalEntries.AsNoTracking().SelectMany(j => j.Lines)
                .Where(l => db.Accounts.Any(a => a.Id == l.AccountId && a.Code == SystemAccountCodes.Merchandise))
                .SumAsync(l => (decimal?)(l.Debit - l.Credit), ct) ?? 0;
            // 出荷して在庫から出したが、売上（と売上原価）が未計上の原価。「商品」勘定には、検収で計上されるまで残っている。
            var pending = await db.SalesSlips.AsNoTracking().Where(s => s.Status == SalesSlipStatus.AwaitingAcceptance)
                .SelectMany(s => s.Lines).Where(l => l.CostKind == SalesLineCostKind.StockIssue)
                .SumAsync(l => (decimal?)l.CostAmount, ct) ?? 0;
            return new InventoryCheck(rows, count, mismatches, balanceAmount, ledger, pending);
        }
        finally
        {
            db.Database.SetCommandTimeout(originalTimeout);
        }
    }

    /// <inheritdoc/>
    public async Task<InventoryRebuildResult> RebuildAsync(CancellationToken ct = default)
    {
        var originalTimeout = db.Database.GetCommandTimeout();
        db.Database.SetCommandTimeout(CommandTimeoutSeconds);
        try
        {
            // 全部消して入れ直すので、コミットの結果が分からない失敗のあとにやり直しても、同じ結果になる。
            var result = await db.Database.CreateExecutionStrategy().ExecuteInTransactionAsync(
                async token =>
                {
                    // 排他ロックを最初に取る。在庫を動かす処理（と仕訳の保存）は、共有ロックを先に取るので、待ち合いが循環しない。
                    await MonthlyBalanceLock.AcquireExclusiveAsync(db, token, "在庫");
                    var before = await db.InventoryBalances.CountAsync(token);
                    var fixedRows = (await ReadCheckAsync(0, token)).Count;
                    await db.Database.ExecuteSqlRawAsync("DELETE FROM [InventoryBalances];", token);
                    await db.Database.ExecuteSqlRawAsync(RebuildSql, token);
                    var after = await db.InventoryBalances.CountAsync(token);
                    return new InventoryRebuildResult(before, after, fixedRows);
                },
                _ => Task.FromResult(false),
                ct);
            LogRebuilt(currentUser.UserName, result.RowsBefore, result.RowsAfter, result.Fixed);
            return result;
        }
        catch (DomainException ex)
        {
            LogRebuildFailed(currentUser.UserName, ex.Message);
            throw;
        }
        catch (DbException ex) when (!ct.IsCancellationRequested)
        {
            // タイムアウトや、受払の合計がマイナスで在庫の制約に反したとき。トランザクションは巻き戻されるので、在庫は変わっていない。
            LogRebuildFailed(currentUser.UserName, ex.Message);
            throw new DomainException(
                "在庫を作り直せませんでした（データベースのエラー。受払の合計がマイナスになる組や、数量の合計が0なのに金額が残る組がある場合も、ここで止まります）。在庫は変更されていません。照合の結果を確かめてください。");
        }
        finally
        {
            db.Database.SetCommandTimeout(originalTimeout);
        }
    }

    /// <summary>照合の SQL を実行して、食い違う行を数え、先頭の行だけを残す（現在のトランザクションがあればその中で）。</summary>
    /// <param name="keep">先頭から残す行数。0 なら件数だけ数える。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>食い違いの件数と、先頭の行（商品・倉庫・ロットの順）。</returns>
    private async Task<(int Count, List<CheckRow> First)> ReadCheckAsync(int keep, CancellationToken ct)
    {
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandTimeout = db.Database.GetCommandTimeout() ?? 30;
        var sql = ReadCheckSql().TrimEnd().TrimEnd(';');
        command.CommandText = keep > 0 ? sql + " ORDER BY [ProductId], [WarehouseId], [LotId];" : sql + ";";
        var connection = command.Connection!;
        var wasClosed = connection.State != System.Data.ConnectionState.Open;
        if (wasClosed)
        {
            await connection.OpenAsync(ct);
        }

        try
        {
            var count = 0;
            var first = new List<CheckRow>();
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                count++;
                if (first.Count < keep)
                {
                    first.Add(new CheckRow(
                        reader.GetInt32(reader.GetOrdinal("ProductId")), reader.GetInt32(reader.GetOrdinal("WarehouseId")), reader.GetInt32(reader.GetOrdinal("LotId")),
                        reader.GetDecimal(reader.GetOrdinal("BalanceQuantity")), reader.GetDecimal(reader.GetOrdinal("BalanceAmount")),
                        reader.GetDecimal(reader.GetOrdinal("MovementQuantity")), reader.GetDecimal(reader.GetOrdinal("MovementAmount"))));
                }
            }

            return (count, first);
        }
        finally
        {
            if (wasClosed)
            {
                await connection.CloseAsync();
            }
        }
    }

    /// <summary>埋め込みリソースの照合の SQL を読む（docs/sql/check-inventory.sql が正本）。</summary>
    /// <returns>SQL。</returns>
    private static string ReadCheckSql()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("check-inventory.sql")
            ?? throw new InvalidOperationException("照合の SQL（check-inventory.sql）が埋め込まれていません。");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>作り直しの記録をログに残す。</summary>
    /// <param name="user">実行したユーザー。</param>
    /// <param name="before">作り直す前の行数。</param>
    /// <param name="after">作り直した後の行数。</param>
    /// <param name="fixedRows">直した行数。</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "在庫を作り直しました。実行者 {User}、作り直し前 {Before} 行、作り直し後 {After} 行、直した行 {FixedRows} 行")]
    private partial void LogRebuilt(string user, int before, int after, int fixedRows);

    /// <summary>作り直しができなかったことをログに残す。</summary>
    /// <param name="user">実行したユーザー。</param>
    /// <param name="reason">できなかった理由。</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "在庫を作り直せませんでした。実行者 {User}、理由 {Reason}")]
    private partial void LogRebuildFailed(string user, string reason);
}
