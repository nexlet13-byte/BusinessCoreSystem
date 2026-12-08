using BusinessCore.Domain.Common;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Masters;

/// <summary>得意先マスタ。</summary>
public class Customer : AuditableEntity, IActivatable
{
    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? NameKana { get; set; }

    /// <summary>帳票の敬称（御中／様）。</summary>
    public string Honorific { get; set; } = "御中";

    public string? PostalCode { get; set; }

    public string? Address { get; set; }

    public string? Phone { get; set; }

    public ClosingType ClosingType { get; set; } = ClosingType.Monthly;

    /// <summary>日付締めの締日（<see cref="ClosingDay"/> の値）。都度締めは空。</summary>
    public List<int> ClosingDayValues { get; set; } = [ClosingDay.EndOfMonthValue];

    public ClosingSchedule ClosingSchedule => ClosingSchedule.Create(ClosingType, ClosingDayValues);

    public PaymentTermType PaymentTerm { get; set; } = PaymentTermType.MonthAndDay;

    /// <summary>「締日から○日後」の日数。</summary>
    public int PaymentDaysAfter { get; set; }

    /// <summary>入金予定月（0=当月, 1=翌月, 2=翌々月）。</summary>
    public int PaymentMonthOffset { get; set; } = 1;

    /// <summary>入金予定日（1〜28、99=末日）。</summary>
    public int PaymentDayValue { get; set; } = ClosingDay.EndOfMonthValue;

    public RevenueRecognitionBasis RevenueRecognitionBasis { get; set; } = RevenueRecognitionBasis.Shipment;

    /// <summary>帳票の印影欄の形式。null は指定なし（会社の設定を使う）。</summary>
    public ReportSealLayout? SealLayout { get; set; }

    /// <summary>消費税の計算単位。null は指定なし（会社の設定）。</summary>
    public TaxCalculationUnit? TaxCalculationUnit { get; set; }

    /// <summary>消費税の端数処理。null は指定なし（会社の設定）。</summary>
    public RoundingMode? TaxRounding { get; set; }

    /// <summary>金額の端数処理。null は指定なし（会社の設定）。</summary>
    public RoundingMode? AmountRounding { get; set; }

    /// <summary>
    /// 請求先（別の得意先）。null はこの得意先自身に請求する。
    /// 請求先がある場合、締日・支払条件・消費税と端数処理は請求先の設定を使う。
    /// </summary>
    public int? BillingCustomerId { get; set; }

    /// <summary>入金予定日が休日の場合の扱い。null は指定なし（会社の設定）。</summary>
    public HolidayAdjustment? HolidayAdjustment { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>締日から入金予定日（請求書の支払期限）を求める。例：末日締め翌月末払い。</summary>
    public DateOnly PaymentDueDateFor(DateOnly closingDate)
    {
        if (PaymentTerm == PaymentTermType.DaysAfterClosing)
        {
            return closingDate.AddDays(PaymentDaysAfter);
        }

        var month = closingDate.AddMonths(PaymentMonthOffset);
        return new ClosingDay(PaymentDayValue).ClosingDateOf(month.Year, month.Month);
    }

    /// <summary>入金予定日が休日なら、得意先（指定なしは会社）の設定で営業日にする。</summary>
    public DateOnly PaymentDueDateFor(DateOnly closingDate, WorkingDayCalendar calendar, HolidayAdjustment companyDefault)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        return calendar.Adjust(PaymentDueDateFor(closingDate), HolidayAdjustment ?? companyDefault, notBefore: closingDate);
    }

    /// <summary>締日をそろえ、支払条件に矛盾がないことを確認する。保存の前に呼ぶ。</summary>
    public void NormalizeTerms()
    {
        var schedule = ClosingSchedule;
        ClosingDayValues = schedule.Days.Select(d => d.Value).ToList();

        if (PaymentTerm == PaymentTermType.DaysAfterClosing)
        {
            if (PaymentDaysAfter is < 0 or > 365)
            {
                throw new DomainException("締日からの日数は0〜365で指定してください。");
            }

            return;
        }

        // 当月払いは、すべての締日以降の日でなければならない（都度締めは月末の取引もある）。
        var lastClosingDay = schedule.Days.Count == 0 ? ClosingDay.EndOfMonthValue : schedule.Days[^1].Value;
        if (PaymentMonthOffset == 0 && PaymentDayValue < lastClosingDay)
        {
            throw new DomainException("当月払いの入金日が締日より前になります。入金月か入金日を見直してください。");
        }
    }
}
