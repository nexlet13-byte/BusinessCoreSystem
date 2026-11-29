namespace BusinessCore.Domain.Masters;

/// <summary>
/// 締日。1〜28日、または末日（<see cref="EndOfMonth"/>）。
/// 29〜31日は月によって存在しないため、末日締めとして扱う。
/// </summary>
public readonly record struct ClosingDay
{
    public const int EndOfMonthValue = 99;

    public ClosingDay(int value)
    {
        if (value is not (>= 1 and <= 28 or EndOfMonthValue))
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "締日は1〜28、または99（末日）で指定してください。");
        }

        Value = value;
    }

    public static ClosingDay EndOfMonth => new(EndOfMonthValue);

    public int Value { get; }

    public bool IsEndOfMonth => Value == EndOfMonthValue;

    public string Label => IsEndOfMonth ? "末日締め" : $"{Value}日締め";

    /// <summary>指定した年月の締日の日付。</summary>
    public DateOnly ClosingDateOf(int year, int month)
        => new(year, month, IsEndOfMonth ? DateTime.DaysInMonth(year, month) : Value);

    /// <summary>取引日が属する締め期間の締日（例：20日締めで 1/21 → 2/20）。</summary>
    public DateOnly ClosingDateFor(DateOnly transactionDate)
    {
        var thisMonth = ClosingDateOf(transactionDate.Year, transactionDate.Month);
        if (transactionDate <= thisMonth)
        {
            return thisMonth;
        }

        var next = transactionDate.AddMonths(1);
        return ClosingDateOf(next.Year, next.Month);
    }

    /// <summary>締日から、その締め期間（前回締日の翌日〜今回締日）を求める。</summary>
    public (DateOnly From, DateOnly To) PeriodEndingOn(DateOnly closingDate)
    {
        if (ClosingDateOf(closingDate.Year, closingDate.Month) != closingDate)
        {
            throw new ArgumentException($"{closingDate:yyyy/MM/dd} は {Label} の締日ではありません。", nameof(closingDate));
        }

        var prevMonth = closingDate.AddMonths(-1);
        var previousClosing = ClosingDateOf(prevMonth.Year, prevMonth.Month);
        return (previousClosing.AddDays(1), closingDate);
    }

    public override string ToString() => Label;
}
