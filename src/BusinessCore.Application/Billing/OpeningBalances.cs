using BusinessCore.Application.Abstractions;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Billing;

/// <summary>開始残高を登録した請求先に、切替日以前の取引を重ねて登録しないための確認。</summary>
internal static class OpeningBalances
{
    /// <summary>取引の日付が、開始残高の切替日より後であることを確認する。</summary>
    /// <param name="db">データベース。</param>
    /// <param name="billingCustomerId">請求先の得意先の Id。</param>
    /// <param name="date">取引の日付。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public static async Task EnsureAfterCutoverAsync(IAppDbContext db, int billingCustomerId, DateOnly date, CancellationToken ct)
    {
        var cutover = await db.OpeningBalances
            .Where(o => o.CustomerId == billingCustomerId && o.Status == OpeningBalanceStatus.Active)
            .Select(o => (DateOnly?)o.CutoverDate)
            .FirstOrDefaultAsync(ct);
        if (date <= cutover)
        {
            throw new DomainException(
                $"この請求先は {cutover:yyyy/MM/dd} までの取引を開始残高に含めています。それより後の日付で登録してください。");
        }
    }
}
