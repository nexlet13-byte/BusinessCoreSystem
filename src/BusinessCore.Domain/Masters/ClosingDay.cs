namespace BusinessCore.Domain.Masters;

/// <summary>
/// 締日。1〜28日、または末日（<see cref="EndOfMonth"/>）。
/// 29〜31日は月によって存在しないため、末日締めとして扱う。
/// </summary>
public readonly record struct ClosingDay
{
    /// <summary>末日締めを表す値。</summary>
    public const int EndOfMonthValue = 99;

    /// <summary>締日を作る。</summary>
    /// <param name="value">締日（1～28、末日は99）。</param>
    public ClosingDay(int value)
    {
        if (value is not (>= 1 and <= 28 or EndOfMonthValue))
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "締日は1〜28、または99（末日）で指定してください。");
        }

        Value = value;
    }

    /// <summary>末日締め。</summary>
    public static ClosingDay EndOfMonth => new(EndOfMonthValue);

    /// <summary>締日の値（1～28、末日は99）。</summary>
    public int Value { get; }

    /// <summary>末日締めかどうか。</summary>
    public bool IsEndOfMonth => Value == EndOfMonthValue;

    /// <summary>画面や帳票に表示する名称（例：「20日締め」）。</summary>
    public string Label => IsEndOfMonth ? "末日締め" : $"{Value}日締め";

    /// <summary>指定した年月の締日の日付。</summary>
    /// <param name="year">年。</param>
    /// <param name="month">月。</param>
    /// <returns>締日の日付。</returns>
    public DateOnly ClosingDateOf(int year, int month)
        => new(year, month, IsEndOfMonth ? DateTime.DaysInMonth(year, month) : Value);

    /// <summary>取引日が属する締め期間の締日（例：20日締めで 1/21 → 2/20）。</summary>
    /// <param name="transactionDate">取引日。</param>
    /// <returns>取引日が属する締め期間の締日。</returns>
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
    /// <param name="closingDate">締日。</param>
    /// <returns>締め期間の開始日と締日。</returns>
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

    /// <summary>締日の表示名称を返す。</summary>
    /// <returns>「20日締め」のような名称。</returns>
    public override string ToString() => Label;
}
