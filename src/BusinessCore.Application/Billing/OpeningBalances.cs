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
    /// <param name="customerIds">取引の得意先と請求先の Id（請求先を付け替えた後も、前の残高と重ならないように両方を見る）。</param>
    /// <param name="date">取引の日付。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public static async Task EnsureAfterCutoverAsync(IAppDbContext db, int[] customerIds, DateOnly date, CancellationToken ct)
    {
        var cutover = await db.OpeningBalances
            .Where(o => customerIds.Contains(o.CustomerId) && o.Status == OpeningBalanceStatus.Active)
            .MaxAsync(o => (DateOnly?)o.CutoverDate, ct);
        if (date <= cutover)
        {
            throw new DomainException(
                $"この請求先は {cutover:yyyy/MM/dd} までの取引を開始残高に含めています。それより後の日付で登録してください。");
        }
    }
}
