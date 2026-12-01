using System.ComponentModel.DataAnnotations;
using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Masters;

/// <summary>締め方。</summary>
public enum ClosingType
{
    [Display(Name = "日付締め")]
    Monthly = 1,

    [Display(Name = "都度締め")]
    PerTransaction = 2,
}

/// <summary>
/// 締めの予定。日付締めは月に最大 <see cref="MaxDays"/> 回（五十日の締めまで）、都度締めは取引の都度締める。
/// </summary>
public sealed class ClosingSchedule
{
    public const int MaxDays = 6;

    private ClosingSchedule(ClosingType type, IReadOnlyList<ClosingDay> days)
    {
        Type = type;
        Days = days;
    }

    public ClosingType Type { get; }

    /// <summary>日付締めの締日（昇順、末日が最後）。都度締めは空。</summary>
    public IReadOnlyList<ClosingDay> Days { get; }

    /// <summary>
    /// 締日を整えて作る。29〜31日は月によって存在しないため末日にまとめ、重複を除いて並べる。
    /// </summary>
    public static ClosingSchedule Create(ClosingType type, IEnumerable<int> days)
    {
        ArgumentNullException.ThrowIfNull(days);
        if (type == ClosingType.PerTransaction)
        {
            return new ClosingSchedule(type, []);
        }

        var values = days.Select(d => d is >= 29 and <= 31 ? ClosingDay.EndOfMonthValue : d).Distinct().Order().ToList();
        if (values.Count == 0)
        {
            throw new DomainException("締日を1つ以上指定してください。");
        }

        if (values.Count > MaxDays)
        {
            throw new DomainException($"締日は{MaxDays}つまでです。");
        }

        if (values.Any(v => v is not (>= 1 and <= 28 or ClosingDay.EndOfMonthValue)))
        {
            throw new DomainException("締日は1〜28日、または末日を指定してください。");
        }

        return new ClosingSchedule(type, values.Select(v => new ClosingDay(v)).ToList());
    }

    public string Label
        => Type == ClosingType.PerTransaction
            ? "都度締め"
            : string.Join("・", Days.Select(d => d.IsEndOfMonth ? "末日" : $"{d.Value}日")) + "締め";

    /// <summary>取引日が属する締め期間の締日。都度締めは取引日そのもの。</summary>
    public DateOnly ClosingDateFor(DateOnly transactionDate)
        => Type == ClosingType.PerTransaction
            ? transactionDate
            : Days.Min(d => d.ClosingDateFor(transactionDate));

    /// <summary>締日から、その締め期間（前回締日の翌日〜今回締日）を求める。</summary>
    public (DateOnly From, DateOnly To) PeriodEndingOn(DateOnly closingDate)
    {
        if (Type == ClosingType.PerTransaction)
        {
            return (closingDate, closingDate);
        }

        if (ClosingDateFor(closingDate) != closingDate)
        {
            throw new ArgumentException($"{closingDate:yyyy/MM/dd} は {Label} の締日ではありません。", nameof(closingDate));
        }

        var lastMonth = closingDate.AddMonths(-1);
        var previous = Days
            .SelectMany(d => new[]
            {
                d.ClosingDateOf(lastMonth.Year, lastMonth.Month),
                d.ClosingDateOf(closingDate.Year, closingDate.Month),
            })
            .Where(date => date < closingDate)
            .Max();
        return (previous.AddDays(1), closingDate);
    }
}
