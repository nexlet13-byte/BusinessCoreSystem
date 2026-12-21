namespace BusinessCore.Application.Reports;

/// <summary>帳票の期間（開始日から終了日まで）。前年同期など、期間を年単位でずらして比べるときに使う。</summary>
/// <param name="From">開始日。</param>
/// <param name="To">終了日。</param>
public readonly record struct ReportPeriod(DateOnly From, DateOnly To)
{
    /// <summary>
    /// 指定した年数だけ前の期間。終了日が月末なら、前の期間の終了日も月末にする（2025/02/28 の前年同期は 2024/02/29）。
    /// 月末でない日は同じ月日にする。2月29日は、前の年に2月29日がなければ2月28日になる。
    /// </summary>
    /// <param name="years">何年前か。</param>
    /// <returns>前の期間。</returns>
    public ReportPeriod YearsEarlier(int years)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(years);
        var to = To.AddYears(-years);
        if (To.Day == DateTime.DaysInMonth(To.Year, To.Month))
        {
            to = new DateOnly(to.Year, to.Month, DateTime.DaysInMonth(to.Year, to.Month));
        }

        return new ReportPeriod(From.AddYears(-years), to);
    }

    /// <summary>
    /// 前の期間の日付を、今の期間の同じ日付に重ねる（<see cref="YearsEarlier"/> の逆）。
    /// 軸の値を「yyyy-MM」のような文字列で突き合わせず、日付そのものをずらして同じ軸の関数に通すために使う。
    /// 前の年の2月29日は、今の年の2月28日に重なる。
    /// </summary>
    /// <param name="date">前の期間の日付。</param>
    /// <param name="years">何年ずらすか（<see cref="YearsEarlier"/> と同じ年数）。</param>
    /// <returns>今の期間の日付。</returns>
    public static DateOnly Align(DateOnly date, int years) => date.AddYears(years);
}
