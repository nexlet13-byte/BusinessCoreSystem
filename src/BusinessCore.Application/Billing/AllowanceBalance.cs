using BusinessCore.Application.Abstractions;
using BusinessCore.Domain.Accounting;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Billing;

/// <summary>貸倒引当金の残高の求め方。引当金の設定と、貸倒れの入金で同じ式を使う。</summary>
internal static class AllowanceBalance
{
    /// <summary>指定日までの仕訳から、貸倒引当金の残高（貸方 − 借方）を求める。</summary>
    /// <param name="db">データベース。</param>
    /// <param name="asOf">残高を求める日。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>貸倒引当金の残高。</returns>
    public static async Task<decimal> AsOfAsync(IAppDbContext db, DateOnly asOf, CancellationToken ct)
        => await (
            from entry in db.JournalEntries
            where entry.EntryDate <= asOf
            from line in entry.Lines
            join account in db.Accounts on line.AccountId equals account.Id
            where account.Code == SystemAccountCodes.AllowanceForDoubtfulAccounts
            select line.Credit - line.Debit).SumAsync(ct);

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
