using BusinessCore.Application.Abstractions;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Billing;

/// <summary>貸倒引当金の残高の求め方（月次残高と仕訳から）。引当金の設定と、貸倒れの入金で同じ式を使う。</summary>
internal static class AllowanceBalance
{
    /// <summary>指定日までの月次残高と仕訳から、貸倒引当金の残高（貸方 − 借方）を求める。</summary>
    /// <param name="db">データベース。</param>
    /// <param name="asOf">残高を求める日。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>貸倒引当金の残高。</returns>
    public static async Task<decimal> AsOfAsync(IAppDbContext db, DateOnly asOf, CancellationToken ct)
    {
        // 日付までの月のうち、まるごとの月は月次残高から、その日の月の初日から当日までは仕訳から求める。
        // 最大の日付（全期間の意味）は、翌日が作れないので、月次残高だけで求める。
        var all = asOf == DateOnly.MaxValue;
        var monthStart = all ? asOf : new DateOnly(asOf.AddDays(1).Year, asOf.AddDays(1).Month, 1);
        var months = await (
            from b in db.MonthlyBalances
            join account in db.Accounts on b.AccountId equals account.Id
            where account.Code == SystemAccountCodes.AllowanceForDoubtfulAccounts && (all || b.MonthStart < monthStart)
            select b.Credit - b.Debit).SumAsync(ct);
        var days = all ? 0m : await (
            from entry in db.JournalEntries
            where entry.EntryDate >= monthStart && entry.EntryDate <= asOf
            from line in entry.Lines
            join account in db.Accounts on line.AccountId equals account.Id
            where account.Code == SystemAccountCodes.AllowanceForDoubtfulAccounts
            select line.Credit - line.Debit).SumAsync(ct);
        return months + days;
    }

    /// <summary>
    /// 貸倒引当金の残高を変える処理（設定、貸倒れの入金、開始残高）が同時に走ったときに、保存させないための行を、保存の条件に入れる。
    /// 最後の有効な設定と、有効な開始残高の行バージョンを条件にするので、どちらかが同時に登録・取消されたら保存できない。
    /// 設定も開始残高もまだ1件もないときは条件にする行がないので、検出できない（資料に書いてある制限）。
    /// </summary>
    /// <param name="db">データベース。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public static async Task GuardConcurrencyAsync(IAppDbContext db, CancellationToken ct)
    {
        var latest = await db.AllowanceProvisions
            .Where(p => p.Status == AllowanceProvisionStatus.Active)
            .OrderByDescending(p => p.AsOfDate).FirstOrDefaultAsync(ct);
        if (latest is not null)
        {
            db.MarkModified(latest);
        }

        var opening = await db.AllowanceOpeningBalances.FirstOrDefaultAsync(b => b.Status == OpeningBalanceStatus.Active, ct);
        if (opening is not null)
        {
            db.MarkModified(opening);
        }
    }

    /// <summary>
    /// 指定日以降の、貸倒引当金の残高の最小値を求める（指定日の残高と、それより後の各日の残高のうち、いちばん小さいもの）。
    /// 指定日に引当金を減らす仕訳を足しても、これ以降のどの日も残高がマイナスにならない上限になる。
    /// </summary>
    /// <param name="db">データベース。</param>
    /// <param name="startDate">起点の日。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>残高の最小値。</returns>
    public static async Task<decimal> MinimumFromAsync(IAppDbContext db, DateOnly startDate, CancellationToken ct)
    {
        var balance = await AsOfAsync(db, startDate, ct);
        var minimum = balance;
        var daily = await (
            from entry in db.JournalEntries
            where entry.EntryDate > startDate
            from line in entry.Lines
            join account in db.Accounts on line.AccountId equals account.Id
            where account.Code == SystemAccountCodes.AllowanceForDoubtfulAccounts
            group line by entry.EntryDate into g
            orderby g.Key
            select new { Date = g.Key, Delta = g.Sum(l => l.Credit - l.Debit) }).ToListAsync(ct);
        foreach (var day in daily)
        {
            balance += day.Delta;
            minimum = Math.Min(minimum, balance);
        }

        return minimum;
    }
}
