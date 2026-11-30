using System.ComponentModel.DataAnnotations;

namespace BusinessCore.Domain.Masters;

/// <summary>入金予定日が休日の場合の扱い。</summary>
public enum HolidayAdjustment
{
    [Display(Name = "前営業日")]
    Previous = 1,

    [Display(Name = "翌営業日")]
    Next = 2,

    [Display(Name = "調整しない")]
    None = 3,
}

/// <summary>営業日の判定。土曜・日曜と、指定した休日が休み。</summary>
public sealed class WorkingDayCalendar(IEnumerable<DateOnly> holidays)
{
    private readonly HashSet<DateOnly> _holidays = [.. holidays];

    public bool IsWorkingDay(DateOnly date)
        => date.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !_holidays.Contains(date);

    /// <summary>
    /// 休日にあたる日を営業日にずらす。
    /// 前営業日にすると <paramref name="notBefore"/>（締日）より前になる場合は、翌営業日にする。
    /// </summary>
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
