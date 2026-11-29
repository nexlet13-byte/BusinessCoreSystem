namespace BusinessCore.Domain.Accounting;

/// <summary>会計年度（期首日〜期末日）。決算月の末日を期末日とする。</summary>
public readonly record struct FiscalYear(DateOnly Start, DateOnly End)
{
    /// <summary>期首月。決算月の翌月（3月決算なら4月）。</summary>
    public static int StartMonthOf(int closingMonth)
    {
        if (closingMonth is < 1 or > 12)
        {
            throw new ArgumentOutOfRangeException(nameof(closingMonth), closingMonth, "決算月は1〜12で指定してください。");
        }

        return closingMonth % 12 + 1;
    }

    /// <summary>指定した日が属する会計年度。</summary>
    public static FiscalYear Containing(DateOnly date, int closingMonth)
    {
        var startMonth = StartMonthOf(closingMonth);
        var startYear = date.Month >= startMonth ? date.Year : date.Year - 1;
        var start = new DateOnly(startYear, startMonth, 1);
        return new FiscalYear(start, start.AddYears(1).AddDays(-1));
    }
}
