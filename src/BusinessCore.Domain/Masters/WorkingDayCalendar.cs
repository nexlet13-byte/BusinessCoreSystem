using System.ComponentModel.DataAnnotations;

namespace BusinessCore.Domain.Masters;

/// <summary>入金予定日が休日の場合の扱い。</summary>
public enum HolidayAdjustment
{
    /// <summary>前の営業日にする。</summary>
    [Display(Name = "前営業日")]
    Previous = 1,

    /// <summary>次の営業日にする。</summary>
    [Display(Name = "翌営業日")]
    Next = 2,

    /// <summary>休日でもそのままにする。</summary>
    [Display(Name = "調整しない")]
    None = 3,
}

/// <summary>営業日の判定。土曜・日曜と、指定した休日が休み。</summary>
/// <param name="holidays">土日以外の休日の一覧。</param>
public sealed class WorkingDayCalendar(IEnumerable<DateOnly> holidays)
{
    private readonly HashSet<DateOnly> _holidays = [.. holidays];

    /// <summary>営業日かどうかを返す。</summary>
    /// <param name="date">判定する日付。</param>
    /// <returns>土日でも休日でもなければ true。</returns>
    public bool IsWorkingDay(DateOnly date)
        => date.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !_holidays.Contains(date);

    /// <summary>
    /// 休日にあたる日を営業日にずらす。
    /// 前営業日にすると <paramref name="notBefore"/>（締日）より前になる場合は、翌営業日にする。
    /// </summary>
    /// <param name="date">調整する日付。</param>
    /// <param name="adjustment">休日の場合の扱い。</param>
    /// <param name="notBefore">この日より前にはしない日（締日）。</param>
    /// <returns>調整後の日付。</returns>
    public DateOnly Adjust(DateOnly date, HolidayAdjustment adjustment, DateOnly? notBefore = null)
    {
        if (adjustment == HolidayAdjustment.None)
        {
            return date;
        }

        var step = adjustment == HolidayAdjustment.Previous ? -1 : 1;
        var result = date;
        while (!IsWorkingDay(result))
        {
            result = result.AddDays(step);
        }

        return result < notBefore ? Adjust(date, HolidayAdjustment.Next) : result;
    }
}
