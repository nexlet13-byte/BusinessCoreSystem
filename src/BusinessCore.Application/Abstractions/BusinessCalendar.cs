namespace BusinessCore.Application.Abstractions;

/// <summary>
/// 業務日付。Azure App Service は UTC で動くため、受注日・出荷日などは日本時間に変換して求める。
/// （UTC のままだと、日本時間の 0〜9時の取引が前日扱いになってしまう。）
/// </summary>
public static class BusinessCalendar
{
    /// <summary>日本のタイムゾーン。</summary>
    public static readonly TimeZoneInfo Japan = TimeZoneInfo.FindSystemTimeZoneById("Asia/Tokyo");

    /// <summary>日本時間での今日の日付を返す。</summary>
    /// <param name="timeProvider">現在時刻の提供元。</param>
    /// <returns>日本の今日の日付。</returns>
    public static DateOnly Today(this TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        var now = TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), Japan);
        return DateOnly.FromDateTime(now.DateTime);
    }

    /// <summary>UTC の日時を日本時間に変換する。</summary>
    /// <param name="utc">UTC の日時。</param>
    /// <returns>日本時間の日時。</returns>
    public static DateTime ToJapanTime(DateTime utc)
        => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Japan);
}
