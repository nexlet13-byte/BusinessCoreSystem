using System.Data.Common;
using System.Reflection;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Accounting;
using BusinessCore.Domain.Common;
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

    /// <summary>今ある仕訳明細から、月次残高の行を作る（空のテーブルに対して）。マイグレーション AddMonthlyBalances の文に、仕入先の列を足したもの（移行の文は過去の内容なので変えない）。</summary>
    private const string RebuildSql = """
        INSERT INTO [MonthlyBalances] ([MonthStart], [AccountId], [CustomerId], [SupplierId], [Debit], [Credit])
        SELECT DATEFROMPARTS(YEAR(e.[EntryDate]), MONTH(e.[EntryDate]), 1), l.[AccountId], ISNULL(l.[CustomerId], 0), ISNULL(l.[SupplierId], 0), SUM(l.[Debit]), SUM(l.[Credit])
        FROM [JournalLines] l
        INNER JOIN [JournalEntries] e ON e.[Id] = l.[JournalEntryId]
        GROUP BY DATEFROMPARTS(YEAR(e.[EntryDate]), MONTH(e.[EntryDate]), 1), l.[AccountId], ISNULL(l.[CustomerId], 0), ISNULL(l.[SupplierId], 0)
        ORDER BY l.[AccountId], ISNULL(l.[CustomerId], 0), ISNULL(l.[SupplierId], 0), DATEFROMPARTS(YEAR(e.[EntryDate]), MONTH(e.[EntryDate]), 1);
        """;

    /// <summary>照合の SQL の1行（列名は SQL の別名）。</summary>
    /// <param name="MonthStart">月初。</param>
    /// <param name="AccountId">勘定科目の Id。</param>
    /// <param name="CustomerId">補助の得意先の Id（なしは 0）。</param>
    /// <param name="SupplierId">補助の仕入先の Id（なしは 0）。</param>
    /// <param name="MonthlyDebit">月次残高の借方。</param>
    /// <param name="MonthlyCredit">月次残高の貸方。</param>
    /// <param name="JournalDebit">仕訳の借方。</param>
    /// <param name="JournalCredit">仕訳の貸方。</param>
    private sealed record CheckRow(
        DateOnly MonthStart, int AccountId, int CustomerId, int SupplierId, decimal? MonthlyDebit, decimal? MonthlyCredit, decimal? JournalDebit, decimal? JournalCredit);

    /// <summary>照合の集計。全行は持たず、件数と、先頭の行だけを持つ。</summary>
    private sealed class CheckSummary
    {
        /// <summary>食い違う行の数。</summary>
        public int Count { get; set; }

        /// <summary>仕訳にない（月次残高だけにある）行の数。</summary>
        public int OnlyMonthly { get; set; }

        /// <summary>月次残高にない（仕訳だけにある）行の数。</summary>
        public int OnlyJournal { get; set; }

        /// <summary>先頭の行（月、科目、得意先、仕入先の順）。</summary>
        public List<CheckRow> First { get; } = [];
    }

    /// <inheritdoc/>
    public async Task<MonthlyBalanceCheck> CheckAsync(CancellationToken ct = default)
    {
        // 全仕訳を集計するので、既定の待ち時間（30秒）では足りないことがある（小さな構成では手元の何倍も遅い）。
        var originalTimeout = db.Database.GetCommandTimeout();
        db.Database.SetCommandTimeout(RebuildCommandTimeoutSeconds);
        try
        {
            var summary = await ReadCheckAsync(DisplayLimit, ct);
            var monthlyRows = await db.MonthlyBalances.CountAsync(ct);
            var journalRows = monthlyRows - summary.OnlyMonthly + summary.OnlyJournal;

            // 名称は、マスタの必要な列だけを読んで引き当てる（Id の一覧を IN 句で渡さない）。
            var accounts = await db.Accounts.AsNoTracking().Select(a => new { a.Id, a.Code, a.Name }).ToDictionaryAsync(a => a.Id, ct);
            var customers = summary.First.Any(r => r.CustomerId != 0)
                ? await db.Customers.AsNoTracking().Select(c => new { c.Id, c.Code, c.Name }).ToDictionaryAsync(c => c.Id, ct)
                : [];
            var suppliers = summary.First.Any(r => r.SupplierId != 0)
                ? await db.Suppliers.AsNoTracking().Select(s => new { s.Id, s.Code, s.Name }).ToDictionaryAsync(s => s.Id, ct)
                : [];
            var mismatches = summary.First.Select(r =>
            {
                var account = accounts.GetValueOrDefault(r.AccountId);
                var customer = customers.GetValueOrDefault(r.CustomerId);
                var supplier = suppliers.GetValueOrDefault(r.SupplierId);
                return new MonthlyBalanceMismatch(
                    r.MonthStart, account?.Code ?? $"(科目 {r.AccountId})", account?.Name ?? string.Empty,
                    r.SupplierId != 0 ? supplier?.Code ?? $"(仕入先 {r.SupplierId})" : r.CustomerId == 0 ? null : customer?.Code ?? $"(得意先 {r.CustomerId})",
                    r.SupplierId != 0 ? supplier?.Name : customer?.Name,
                    r.MonthlyDebit, r.MonthlyCredit, r.JournalDebit, r.JournalCredit);
            }).ToList();
            return new MonthlyBalanceCheck(monthlyRows, journalRows, summary.Count, mismatches);
        }
        finally
        {
            db.Database.SetCommandTimeout(originalTimeout);
        }
    }

    /// <inheritdoc/>
    public async Task<MonthlyBalanceRebuildResult> RebuildAsync(CancellationToken ct = default)
    {
        var originalTimeout = db.Database.GetCommandTimeout();
        db.Database.SetCommandTimeout(RebuildCommandTimeoutSeconds);
        try
        {
            // コミットの結果が分からない失敗のあとにやり直しても、同じ結果になる（全部消して入れ直す）ので、成功したかの確認は要らない。
            // その場合の行数と「直した行」は、やり直した回の値になる。
            var result = await db.Database.CreateExecutionStrategy().ExecuteInTransactionAsync(
                async token =>
                {
                    // 排他ロックを最初に取る。仕訳を含む保存は、共有ロックを先に取ってから月次残高に触るので、待ち合いが循環しない。
                    await MonthlyBalanceLock.AcquireExclusiveAsync(db, token);
                    var before = await db.MonthlyBalances.CountAsync(token);
                    var fixedRows = (await ReadCheckAsync(0, token)).Count;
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
        catch (DomainException ex)
        {
            LogRebuildFailed(currentUser.UserName, ex.Message);
            throw;
        }
        catch (DbException ex) when (!ct.IsCancellationRequested)
        {
            // タイムアウトなど。トランザクションは巻き戻されるので、月次残高は変わっていない。
            LogRebuildFailed(currentUser.UserName, ex.Message);
            throw new DomainException("月次残高を作り直せませんでした（データベースのエラー）。月次残高は変更されていません。しばらくしてからやり直してください。");
        }
        finally
        {
            db.Database.SetCommandTimeout(originalTimeout);
        }
    }

    /// <summary>
    /// 照合の SQL を実行して、食い違う行を数え、先頭の行だけを残す（全行は持たない。現在のトランザクションがあればその中で）。
    /// </summary>
    /// <param name="keep">先頭から残す行数。0 なら件数だけ数える（並べ替えもしない）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>食い違いの件数と先頭の行。</returns>
    private async Task<CheckSummary> ReadCheckAsync(int keep, CancellationToken ct)
    {
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandTimeout = db.Database.GetCommandTimeout() ?? 30;

        // 照合の SQL は、1つの SELECT で終わる。表示するときだけ、月・科目・得意先・仕入先の順に並べる。
        var sql = ReadCheckSql().TrimEnd().TrimEnd(';');
        command.CommandText = keep > 0 ? sql + " ORDER BY [MonthStart], [AccountId], [CustomerId], [SupplierId];" : sql + ";";
        var connection = command.Connection!;
        var wasClosed = connection.State != System.Data.ConnectionState.Open;
        if (wasClosed)
        {
            await connection.OpenAsync(ct);
        }

        try
        {
            var summary = new CheckSummary();
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var row = new CheckRow(
                    DateOnly.FromDateTime(reader.GetDateTime(reader.GetOrdinal("MonthStart"))),
                    reader.GetInt32(reader.GetOrdinal("AccountId")), reader.GetInt32(reader.GetOrdinal("CustomerId")), reader.GetInt32(reader.GetOrdinal("SupplierId")),
                    Decimal(reader, "MonthlyDebit"), Decimal(reader, "MonthlyCredit"), Decimal(reader, "JournalDebit"), Decimal(reader, "JournalCredit"));
                summary.Count++;
                summary.OnlyMonthly += row.JournalDebit is null ? 1 : 0;
                summary.OnlyJournal += row.MonthlyDebit is null ? 1 : 0;
                if (summary.First.Count < keep)
                {
                    summary.First.Add(row);
                }
            }

            return summary;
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

    /// <summary>作り直しができなかったことをログに残す。</summary>
    /// <param name="user">実行したユーザー。</param>
    /// <param name="reason">できなかった理由。</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "月次残高を作り直せませんでした。実行者 {User}、理由 {Reason}")]
    private partial void LogRebuildFailed(string user, string reason);
}
