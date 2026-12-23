using System.Data.Common;
using System.Reflection;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Accounting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace BusinessCore.Infrastructure.Persistence;

/// <summary>
/// 月次残高の保守（残高再計算）の実装。照合は docs/sql/check-monthly-balances.sql（埋め込みリソース）、
/// 作り直しは、排他ロックを取ってから、全部消して仕訳から入れ直す。
/// </summary>
/// <param name="db">データベース。</param>
/// <param name="currentUser">ログインユーザー（作り直しの記録に使う）。</param>
/// <param name="logger">ログ。</param>
public sealed partial class MonthlyBalanceMaintenance(BusinessCoreDbContext db, ICurrentUser currentUser, ILogger<MonthlyBalanceMaintenance> logger) : IMonthlyBalanceMaintenance
{
    /// <summary>画面に出す食い違いの最大の行数。</summary>
    private const int DisplayLimit = 200;

    /// <summary>作り直しの待ち時間（秒）。仕訳の件数が多くても足りるように、既定のコマンドの待ち時間より長くする。</summary>
    private const int RebuildCommandTimeoutSeconds = 600;

    /// <summary>今ある仕訳明細から、月次残高の行を作る（空のテーブルに対して）。マイグレーション AddMonthlyBalances の文と同じ内容。</summary>
    private const string RebuildSql = """
        INSERT INTO [MonthlyBalances] ([MonthStart], [AccountId], [CustomerId], [Debit], [Credit])
        SELECT DATEFROMPARTS(YEAR(e.[EntryDate]), MONTH(e.[EntryDate]), 1), l.[AccountId], ISNULL(l.[CustomerId], 0), SUM(l.[Debit]), SUM(l.[Credit])
        FROM [JournalLines] l
        INNER JOIN [JournalEntries] e ON e.[Id] = l.[JournalEntryId]
        GROUP BY DATEFROMPARTS(YEAR(e.[EntryDate]), MONTH(e.[EntryDate]), 1), l.[AccountId], ISNULL(l.[CustomerId], 0)
        ORDER BY l.[AccountId], ISNULL(l.[CustomerId], 0), DATEFROMPARTS(YEAR(e.[EntryDate]), MONTH(e.[EntryDate]), 1);
        """;

    /// <summary>照合の SQL の1行（列名は SQL の別名）。</summary>
    /// <param name="MonthStart">月初。</param>
    /// <param name="AccountId">勘定科目の Id。</param>
    /// <param name="CustomerId">補助の得意先の Id（なしは 0）。</param>
    /// <param name="MonthlyDebit">月次残高の借方。</param>
    /// <param name="MonthlyCredit">月次残高の貸方。</param>
    /// <param name="JournalDebit">仕訳の借方。</param>
    /// <param name="JournalCredit">仕訳の貸方。</param>
    private sealed record CheckRow(
        DateOnly MonthStart, int AccountId, int CustomerId, decimal? MonthlyDebit, decimal? MonthlyCredit, decimal? JournalDebit, decimal? JournalCredit);

    /// <inheritdoc/>
    public async Task<MonthlyBalanceCheck> CheckAsync(CancellationToken ct = default)
    {
        var rows = await ReadCheckRowsAsync(ct);
        var monthlyRows = await db.MonthlyBalances.CountAsync(ct);
        var journalRows = monthlyRows - rows.Count(r => r.JournalDebit is null) + rows.Count(r => r.MonthlyDebit is null);

        var shown = rows.OrderBy(r => r.MonthStart).ThenBy(r => r.AccountId).ThenBy(r => r.CustomerId).Take(DisplayLimit).ToList();

        // 名称は、マスタの必要な列だけを読んで引き当てる（Id の一覧を IN 句で渡さない）。
        var accounts = await db.Accounts.AsNoTracking().Select(a => new { a.Id, a.Code, a.Name }).ToDictionaryAsync(a => a.Id, ct);
        var customers = shown.Any(r => r.CustomerId != 0)
            ? await db.Customers.AsNoTracking().Select(c => new { c.Id, c.Code, c.Name }).ToDictionaryAsync(c => c.Id, ct)
            : [];
        var mismatches = shown.Select(r =>
        {
            var account = accounts.GetValueOrDefault(r.AccountId);
            var customer = customers.GetValueOrDefault(r.CustomerId);
            return new MonthlyBalanceMismatch(
                r.MonthStart, account?.Code ?? $"(科目 {r.AccountId})", account?.Name ?? string.Empty,
                r.CustomerId == 0 ? null : customer?.Code ?? $"(得意先 {r.CustomerId})", customer?.Name,
                r.MonthlyDebit, r.MonthlyCredit, r.JournalDebit, r.JournalCredit);
        }).ToList();
        return new MonthlyBalanceCheck(monthlyRows, journalRows, rows.Count, mismatches);
    }

    /// <inheritdoc/>
    public async Task<MonthlyBalanceRebuildResult> RebuildAsync(CancellationToken ct = default)
    {
        var originalTimeout = db.Database.GetCommandTimeout();
        db.Database.SetCommandTimeout(RebuildCommandTimeoutSeconds);
        try
        {
            var result = await db.Database.CreateExecutionStrategy().ExecuteInTransactionAsync(
                async token =>
                {
                    // 排他ロックを最初に取る。仕訳を含む保存は、共有ロックを先に取ってから月次残高に触るので、待ち合いが循環しない。
                    await MonthlyBalanceLock.AcquireExclusiveAsync(db, token);
                    var before = await db.MonthlyBalances.CountAsync(token);
                    var fixedRows = (await ReadCheckRowsAsync(token)).Count;
                    await db.Database.ExecuteSqlRawAsync("DELETE FROM [MonthlyBalances];", token);
                    await db.Database.ExecuteSqlRawAsync(RebuildSql, token);
                    var after = await db.MonthlyBalances.CountAsync(token);
                    return new MonthlyBalanceRebuildResult(before, after, fixedRows);
                },
                _ => Task.FromResult(false),
                ct);
            LogRebuilt(currentUser.UserName, result.RowsBefore, result.RowsAfter, result.Fixed);
            return result;
        }
        finally
        {
            db.Database.SetCommandTimeout(originalTimeout);
        }
    }

    /// <summary>照合の SQL を実行して、食い違う行をすべて読む（現在のトランザクションがあればその中で）。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>食い違う行。</returns>
    private async Task<List<CheckRow>> ReadCheckRowsAsync(CancellationToken ct)
    {
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = ReadCheckSql();
        var connection = command.Connection!;
        var wasClosed = connection.State != System.Data.ConnectionState.Open;
        if (wasClosed)
        {
            await connection.OpenAsync(ct);
        }

        try
        {
            var result = new List<CheckRow>();
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                result.Add(new CheckRow(
                    DateOnly.FromDateTime(reader.GetDateTime(reader.GetOrdinal("MonthStart"))),
                    reader.GetInt32(reader.GetOrdinal("AccountId")), reader.GetInt32(reader.GetOrdinal("CustomerId")),
                    Decimal(reader, "MonthlyDebit"), Decimal(reader, "MonthlyCredit"), Decimal(reader, "JournalDebit"), Decimal(reader, "JournalCredit")));
            }

            return result;
        }
        finally
        {
            if (wasClosed)
            {
                await connection.CloseAsync();
            }
        }
    }

    /// <summary>列が NULL でなければ金額として読む。</summary>
    /// <param name="reader">読み取り。</param>
    /// <param name="name">列名。</param>
    /// <returns>金額。NULL なら null。</returns>
    private static decimal? Decimal(DbDataReader reader, string name)
    {
        var ordinal = reader.GetOrdinal(name);
        return reader.IsDBNull(ordinal) ? null : reader.GetDecimal(ordinal);
    }

    /// <summary>埋め込みリソースの照合の SQL を読む（docs/sql/check-monthly-balances.sql が正本）。</summary>
    /// <returns>SQL。</returns>
    private static string ReadCheckSql()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("check-monthly-balances.sql")
            ?? throw new InvalidOperationException("照合の SQL（check-monthly-balances.sql）が埋め込まれていません。");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>作り直しの記録をログに残す。</summary>
    /// <param name="user">実行したユーザー。</param>
    /// <param name="before">作り直す前の行数。</param>
    /// <param name="after">作り直した後の行数。</param>
    /// <param name="fixedRows">直した行数。</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "月次残高を作り直しました。実行者 {User}、作り直し前 {Before} 行、作り直し後 {After} 行、直した行 {FixedRows} 行")]
    private partial void LogRebuilt(string user, int before, int after, int fixedRows);
}
