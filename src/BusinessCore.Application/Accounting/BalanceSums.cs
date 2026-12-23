using BusinessCore.Application.Abstractions;
using BusinessCore.Domain.Accounting;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Accounting;

/// <summary>
/// 勘定科目ごとの借方・貸方の合計を、月次残高と仕訳から求める共通の問い合わせ（試算表・元帳の繰越、貸倒引当金の残高）。
/// 月の途中から始まる・終わる分は仕訳から、まるごとの月は月次残高から求めるので、仕訳が増えても読む行数は月数程度で済む。
/// 結果は、仕訳だけから求めた値と同じになる（仕訳が正で、月次残高は仕訳の保存と同じトランザクションで更新されるため）。
/// </summary>
internal static class BalanceSums
{
    /// <summary>期間 [from, toExclusive) の、科目ごとの借方・貸方の合計を求める。</summary>
    /// <param name="db">データベース。</param>
    /// <param name="from">開始日（含む）。null なら、いちばん古い仕訳から。</param>
    /// <param name="toExclusive">終了日の翌日（含まない）。</param>
    /// <param name="customerId">補助の得意先に絞る場合の Id。null なら補助を問わず合計する。</param>
    /// <param name="accountId">勘定科目に絞る場合の Id。null なら全科目（月次残高の索引は科目が先頭の列なので、絞ると読む行が減る）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>科目ごとの合計。</returns>
    public static async Task<IReadOnlyList<AccountSum>> SumAsync(
        IAppDbContext db, DateOnly? from, DateOnly toExclusive, int? customerId, int? accountId, CancellationToken ct)
    {
        if (from is { } empty && empty >= toExclusive)
        {
            return [];
        }

        // 月の初日は C# で求めて定数としてクエリに渡す（式の中で日付を組み立てない）。
        var toMonth = FirstOfMonth(toExclusive);
        DateOnly fullStart;
        if (from is null)
        {
            fullStart = DateOnly.MinValue;
        }
        else
        {
            var fromDay = from.Value;
            fullStart = fromDay.Day == 1 ? fromDay : FirstOfMonth(fromDay).AddMonths(1);
        }

        var sums = new Dictionary<int, AccountSum>();
        void Add(IEnumerable<AccountSum> rows)
        {
            foreach (var r in rows)
            {
                var current = sums.GetValueOrDefault(r.AccountId);
                sums[r.AccountId] = new AccountSum(r.AccountId, current.Debit + r.Debit, current.Credit + r.Credit);
            }
        }

        if (from is { } start && fullStart >= toMonth)
        {
            // 期間がまるごとの月を含まない（同じ月の中など）。仕訳だけで求める。
            Add(await JournalSumsAsync(db, start, toExclusive, customerId, accountId, ct));
            return [.. sums.Values];
        }

        if (from is { } head && head < fullStart)
        {
            Add(await JournalSumsAsync(db, head, fullStart, customerId, accountId, ct));
        }

        Add(await MonthSumsAsync(db, fullStart, toMonth, customerId, accountId, ct));
        if (toMonth < toExclusive)
        {
            Add(await JournalSumsAsync(db, toMonth, toExclusive, customerId, accountId, ct));
        }

        return [.. sums.Values];
    }

    /// <summary>月の初日を返す。</summary>
    /// <param name="date">日付。</param>
    /// <returns>その月の1日。</returns>
    private static DateOnly FirstOfMonth(DateOnly date) => new(date.Year, date.Month, 1);

    /// <summary>月次残高から、月の初日が [firstMonth, endMonth) の月を科目ごとに合計する。</summary>
    /// <param name="db">データベース。</param>
    /// <param name="firstMonth">最初の月の初日（含む）。</param>
    /// <param name="endMonth">最後の月の翌月の初日（含まない）。</param>
    /// <param name="customerId">補助の得意先に絞る場合の Id。</param>
    /// <param name="accountId">勘定科目に絞る場合の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>科目ごとの合計。</returns>
    private static async Task<List<AccountSum>> MonthSumsAsync(
        IAppDbContext db, DateOnly firstMonth, DateOnly endMonth, int? customerId, int? accountId, CancellationToken ct)
    {
        // 絞り込みは、条件があるときだけ Where を足す（「null なら条件なし」を SQL に残すと、索引で絞れない計画になりやすい）。
        var months = db.MonthlyBalances.AsNoTracking().Where(b => b.MonthStart >= firstMonth && b.MonthStart < endMonth);
        if (accountId is { } account)
        {
            months = months.Where(b => b.AccountId == account);
        }

        if (customerId is { } customer)
        {
            months = months.Where(b => b.CustomerId == customer);
        }

        var rows = await months
            .GroupBy(b => b.AccountId)
            .Select(g => new { AccountId = g.Key, Debit = g.Sum(b => b.Debit), Credit = g.Sum(b => b.Credit) })
            .ToListAsync(ct);
        return rows.Select(r => new AccountSum(r.AccountId, r.Debit, r.Credit)).ToList();
    }

    /// <summary>仕訳から、日付が [from, toExclusive) の行を科目ごとに合計する。</summary>
    /// <param name="db">データベース。</param>
    /// <param name="from">開始日（含む）。</param>
    /// <param name="toExclusive">終了日の翌日（含まない）。</param>
    /// <param name="customerId">補助の得意先に絞る場合の Id。</param>
    /// <param name="accountId">勘定科目に絞る場合の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>科目ごとの合計。</returns>
    private static async Task<List<AccountSum>> JournalSumsAsync(
        IAppDbContext db, DateOnly from, DateOnly toExclusive, int? customerId, int? accountId, CancellationToken ct)
    {
        var lines = db.JournalEntries.AsNoTracking()
            .Where(j => j.EntryDate >= from && j.EntryDate < toExclusive)
            .SelectMany(j => j.Lines);
        if (accountId is { } account)
        {
            lines = lines.Where(l => l.AccountId == account);
        }

        if (customerId is { } customer)
        {
            lines = lines.Where(l => l.CustomerId == customer);
        }

        var rows = await lines
            .GroupBy(l => l.AccountId)
            .Select(g => new { AccountId = g.Key, Debit = g.Sum(l => l.Debit), Credit = g.Sum(l => l.Credit) })
            .ToListAsync(ct);
        return rows.Select(r => new AccountSum(r.AccountId, r.Debit, r.Credit)).ToList();
    }
}
