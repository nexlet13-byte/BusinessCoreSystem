namespace BusinessCore.Domain.Accounting;

/// <summary>会計年度（期首日〜期末日）。決算月の末日を期末日とする。</summary>
/// <param name="Start">期首日。</param>
/// <param name="End">期末日。</param>
public readonly record struct FiscalYear(DateOnly Start, DateOnly End)
{
    /// <summary>指定した日が、この会計年度（期首日〜期末日）に入るか。</summary>
    /// <param name="date">対象の日付。</param>
    /// <returns>入るなら true。</returns>
    public bool Contains(DateOnly date) => date >= Start && date <= End;

    /// <summary>期首月。決算月の翌月（3月決算なら4月）。</summary>
    /// <param name="closingMonth">決算月（1～12）。</param>
    /// <returns>期首月。</returns>
    public static int StartMonthOf(int closingMonth)
    {
        if (closingMonth is < 1 or > 12)
        {
            throw new ArgumentOutOfRangeException(nameof(closingMonth), closingMonth, "決算月は1〜12で指定してください。");
        }

        return closingMonth % 12 + 1;
    }

    /// <summary>指定した日が属する会計年度。</summary>
    /// <param name="date">対象の日付。</param>
    /// <param name="closingMonth">決算月（1～12）。</param>
    /// <returns>その日付を含む会計年度。</returns>
    public static FiscalYear Containing(DateOnly date, int closingMonth)
    {
        var startMonth = StartMonthOf(closingMonth);
        var startYear = date.Month >= startMonth ? date.Year : date.Year - 1;
        var start = new DateOnly(startYear, startMonth, 1);
        return new FiscalYear(start, start.AddYears(1).AddDays(-1));
    }
}
