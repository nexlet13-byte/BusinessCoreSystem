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
}
