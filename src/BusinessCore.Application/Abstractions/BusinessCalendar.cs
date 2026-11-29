namespace BusinessCore.Application.Abstractions;

/// <summary>
/// 業務日付。Azure App Service は UTC で動くため、受注日・出荷日などは日本時間に変換して求める。
/// （UTC のままだと、日本時間の 0〜9時の取引が前日扱いになってしまう。）
/// </summary>
public static class BusinessCalendar
{
    public static readonly TimeZoneInfo Japan = TimeZoneInfo.FindSystemTimeZoneById("Asia/Tokyo");

    public static DateOnly Today(this TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        var now = TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), Japan);
        return DateOnly.FromDateTime(now.DateTime);
    }

    public static DateTime ToJapanTime(DateTime utc)
        => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Japan);
}
