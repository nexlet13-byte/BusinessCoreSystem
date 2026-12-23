using BusinessCore.Application.Abstractions;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Accounting;

/// <summary>元帳・試算表の集計期間。</summary>
/// <param name="From">開始日。</param>
/// <param name="To">終了日。</param>
public sealed record LedgerPeriod(DateOnly From, DateOnly To);

/// <summary>試算表の表示内容。</summary>
/// <param name="Period">期間。</param>
/// <param name="Rows">科目ごとの行。</param>
public sealed record TrialBalanceView(LedgerPeriod Period, IReadOnlyList<TrialBalanceRow> Rows);

/// <summary>総勘定元帳の1行。残高は借方がプラス。</summary>
/// <param name="Date">日付。</param>
/// <param name="EntryNumber">仕訳番号。</param>
/// <param name="CounterAccount">相手科目。</param>
/// <param name="Description">摘要。</param>
/// <param name="CustomerName">補助の得意先名。</param>
/// <param name="Debit">借方の金額。</param>
/// <param name="Credit">貸方の金額。</param>
/// <param name="Balance">残高。</param>
public sealed record LedgerRow(
    DateOnly Date, string EntryNumber, string CounterAccount, string Description, string? CustomerName,
    decimal Debit, decimal Credit, decimal Balance);

/// <summary>総勘定元帳の表示内容。</summary>
/// <param name="Account">勘定科目。</param>
/// <param name="Period">期間。</param>
/// <param name="Carried">繰越残高。</param>
/// <param name="Rows">元帳の行。</param>
public sealed record LedgerView(
    Account Account, LedgerPeriod Period, decimal Carried, IReadOnlyList<LedgerRow> Rows);

/// <summary>総勘定元帳と試算表の照会。繰越と期間の合計は月次残高と仕訳から求め、元帳の明細は仕訳を読む。</summary>
/// <param name="db">データベース。</param>
/// <param name="fiscalCalendar">会計期間の照会。</param>
/// <param name="timeProvider">現在時刻の提供元。</param>
public sealed class LedgerService(IAppDbContext db, FiscalCalendar fiscalCalendar, TimeProvider timeProvider)
{
    /// <summary>相手科目が2つ以上ある場合の表示。</summary>
    private const string Sundry = "諸口";

    /// <summary>
    /// 期間を決める。指定がなければ、期首日から今日まで。2つの会計年度にまたがる指定はできない。
    /// </summary>
    /// <param name="from">開始日の指定。</param>
    /// <param name="to">終了日の指定。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>集計期間。</returns>
    public async Task<LedgerPeriod> ResolvePeriodAsync(DateOnly? from, DateOnly? to, CancellationToken ct = default)
    {
        var today = timeProvider.Today();
        var year = await fiscalCalendar.ContainingAsync(from ?? to ?? today, ct);
        var start = from ?? year.Start;
        var end = to ?? (today >= start && today <= year.End ? today : year.End);
        if (start > end)
        {
            throw new DomainException("期間の開始日が終了日より後になっています。");
        }

        if (end > year.End)
        {
            throw new DomainException(
                $"期間は1つの会計年度（{year.Start:yyyy/MM/dd}～{year.End:yyyy/MM/dd}）の中で指定してください。");
        }

        return new LedgerPeriod(start, end);
    }

    /// <summary>合計残高試算表を作る。</summary>
    /// <param name="period">集計期間。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>試算表。</returns>
    public async Task<TrialBalanceView> GetTrialBalanceAsync(LedgerPeriod period, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(period);
        var rows = await CalculateAsync(period, customerId: null, accountCode: null, ct);
        return new TrialBalanceView(period, rows.Where(r => r.HasActivity).ToList());
    }

    /// <summary>勘定科目を表示順に返す。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>勘定科目の一覧。</returns>
    public Task<List<Account>> GetAccountsAsync(CancellationToken ct = default)
        => db.Accounts.AsNoTracking()
            .OrderBy(a => a.Category).ThenBy(a => a.DisplayOrder).ThenBy(a => a.Code)
            .ToListAsync(ct);

    /// <summary>勘定科目の元帳。得意先を指定すると、その得意先の行だけにする（得意先元帳）。</summary>
    /// <param name="accountCode">勘定科目コード。</param>
    /// <param name="period">集計期間。</param>
    /// <param name="customerId">得意先元帳の場合の得意先の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>元帳（科目がなければ null）。</returns>
    public async Task<LedgerView?> GetLedgerAsync(
        string accountCode, LedgerPeriod period, int? customerId = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(period);
        var row = (await CalculateAsync(period, customerId, accountCode, ct)).FirstOrDefault(r => r.Account.Code == accountCode);
        if (row is null)
        {
            return null;
        }

        var accountId = row.Account.Id;
        var entries = await db.JournalEntries.AsNoTracking().Include(j => j.Lines)
            .Where(j => j.EntryDate >= period.From && j.EntryDate <= period.To
                && j.Lines.Any(l => l.AccountId == accountId && (customerId == null || l.CustomerId == customerId)))
            .OrderBy(j => j.EntryDate).ThenBy(j => j.EntryNumber)
            .ToListAsync(ct);

        var accountNames = await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.Name, ct);

        // 取引先の名称は、表示する明細に取引先があるときだけ、名称の列を読む（Id の一覧を IN 句で渡さない。
        // 仕訳明細に EXISTS でつないで絞るより読み取りが少ない）。取引先を1社に絞ったときは、その1社だけ。
        var needsNames = entries.SelectMany(e => e.Lines)
            .Any(l => l.AccountId == accountId && l.CustomerId != null && (customerId == null || l.CustomerId == customerId));
        var customerNames = needsNames
            ? (await db.Customers.AsNoTracking().Where(c => customerId == null || c.Id == customerId).Select(c => new { c.Id, c.Name }).ToListAsync(ct))
                .ToDictionary(c => c.Id, c => c.Name)
            : [];

        var balance = row.Carried;
        var rows = new List<LedgerRow>();
        foreach (var entry in entries)
        {
            var lines = entry.Lines
                .Where(l => l.AccountId == accountId && (customerId is null || l.CustomerId == customerId))
                .OrderBy(l => l.LineNo);
            foreach (var line in lines)
            {
                // 相手科目は反対側の行の科目。2つ以上あれば諸口。
                var counters = entry.Lines
                    .Where(l => line.Debit != 0 ? l.Credit != 0 : l.Debit != 0)
                    .Select(l => l.AccountId).Distinct().ToList();
                balance += line.Debit - line.Credit;
                rows.Add(new LedgerRow(
                    entry.EntryDate, entry.EntryNumber,
                    counters.Count == 1 ? accountNames[counters[0]] : Sundry,
                    entry.Description,
                    line.CustomerId is { } id ? customerNames[id] : null,
                    line.Debit, line.Credit, balance));
            }
        }

        return new LedgerView(row.Account, period, row.Carried, rows);
    }

    /// <summary>試算表の行を計算する。</summary>
    /// <param name="period">集計期間。</param>
    /// <param name="customerId">得意先に絞る場合の Id。</param>
    /// <param name="accountCode">1つの科目だけが要るとき（元帳）のコード。null なら全科目。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>科目ごとの行。1つの科目に絞ったときは、その科目以外の行の金額は0。</returns>
    private async Task<IReadOnlyList<TrialBalanceRow>> CalculateAsync(
        LedgerPeriod period, int? customerId, string? accountCode, CancellationToken ct)
    {
        var yearStart = (await fiscalCalendar.ContainingAsync(period.From, ct)).Start;
        var accounts = await db.Accounts.AsNoTracking().ToListAsync(ct);

        // 元帳は1つの科目の行だけ使うので、月次残高はその科目だけ読む。繰越利益剰余金の繰越は、全部の損益科目の前年までの合計を
        // 足して求めるので、その科目の元帳だけは全科目を読む。
        var target = accountCode is null ? null : accounts.FirstOrDefault(a => a.Code == accountCode);
        if (accountCode is not null && target is null)
        {
            return [];
        }

        int? accountId = target is null || target.Code == SystemAccountCodes.RetainedEarnings ? null : target.Id;

        // 月次残高と仕訳の組み合わせで求める（過去全期間の仕訳を足し上げない）。
        return TrialBalance.Calculate(
            accounts,
            await BalanceSums.SumAsync(db, null, yearStart, customerId, accountId, ct),
            await BalanceSums.SumAsync(db, yearStart, period.From, customerId, accountId, ct),
            await BalanceSums.SumAsync(db, period.From, period.To.AddDays(1), customerId, accountId, ct));
    }
}
