using BusinessCore.Application.Abstractions;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Masters;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Accounting;

/// <summary>会計期間の照会。会社マスタの決算月から、日付を含む会計年度を決める。</summary>
/// <param name="db">データベース。</param>
public sealed class FiscalCalendar(IAppDbContext db)
{
    /// <summary>会社の決算月を返す。会社マスタが未登録のときは、既定値（3月）。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>決算月。</returns>
    public async Task<int> ClosingMonthAsync(CancellationToken ct = default)
        => await db.CompanyProfiles.AsNoTracking().OrderBy(p => p.Id)
            .Select(p => (int?)p.FiscalClosingMonth).FirstOrDefaultAsync(ct) ?? new CompanyProfile().FiscalClosingMonth;

    /// <summary>日付を含む会計年度を返す。</summary>
    /// <param name="date">日付。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>会計年度。</returns>
    public async Task<FiscalYear> ContainingAsync(DateOnly date, CancellationToken ct = default)
        => FiscalYear.Containing(date, await ClosingMonthAsync(ct));
}
