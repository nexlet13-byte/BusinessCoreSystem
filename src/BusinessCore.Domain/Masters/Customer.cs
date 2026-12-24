using BusinessCore.Domain.Common;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Masters;

/// <summary>得意先マスタ。</summary>
public class Customer : AuditableEntity, IActivatable
{
    /// <summary>得意先コード。</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>得意先名。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>得意先名のカナ。</summary>
    public string? NameKana { get; set; }

    /// <summary>帳票の敬称（御中／様）。</summary>
    public string Honorific { get; set; } = "御中";

    /// <summary>郵便番号。</summary>
    public string? PostalCode { get; set; }

    /// <summary>住所。</summary>
    public string? Address { get; set; }

    /// <summary>電話番号。</summary>
    public string? Phone { get; set; }

    /// <summary>締め方。</summary>
    public ClosingType ClosingType { get; set; } = ClosingType.Monthly;

    /// <summary>
    /// 決済の仕方。現金の得意先は、売上を計上すると同時に現金の入金を自動で登録し、請求書は作らない（締日・支払条件は使わない）。
    /// </summary>
    public SettlementType SettlementType { get; set; } = SettlementType.Credit;

    /// <summary>日付締めの締日（<see cref="ClosingDay"/> の値）。都度締めは空。</summary>
    public List<int> ClosingDayValues { get; set; } = [ClosingDay.EndOfMonthValue];

    /// <summary>締め方と締日から作る締めの予定。</summary>
    public ClosingSchedule ClosingSchedule => ClosingSchedule.Create(ClosingType, ClosingDayValues);

    /// <summary>入金予定日の決め方。</summary>
    public PaymentTermType PaymentTerm { get; set; } = PaymentTermType.MonthAndDay;

    /// <summary>「締日から○日後」の日数。</summary>
    public int PaymentDaysAfter { get; set; }

    /// <summary>入金予定月（0=当月, 1=翌月, 2=翌々月）。</summary>
    public int PaymentMonthOffset { get; set; } = 1;

    /// <summary>入金予定日（1〜28、99=末日）。</summary>
    public int PaymentDayValue { get; set; } = ClosingDay.EndOfMonthValue;

    /// <summary>売上の計上基準。</summary>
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
    /// 輸出免税の取引か（海外の取引先など）。受注・直接売上の「輸出免税の取引」の初期値になる。
    /// 受注と売上伝票には、その時点の値を別に保存する（マスタを後で変えても、過去の伝票は変わらない）。
    /// </summary>
    public bool IsExportTrade { get; set; }

    /// <summary>
    /// 請求先（別の得意先）。null はこの得意先自身に請求する。
    /// 請求先がある場合、締日・支払条件・消費税と端数処理は請求先の設定を使う。
    /// </summary>
    public int? BillingCustomerId { get; set; }

    /// <summary>営業担当者の社員。null は担当者なし。残高一覧などを担当者別に見るために使う。</summary>
    public int? StaffEmployeeId { get; set; }

    /// <summary>入金予定日が休日の場合の扱い。null は指定なし（会社の設定）。</summary>
    public HolidayAdjustment? HolidayAdjustment { get; set; }

    /// <summary>有効かどうか。無効にした得意先は、新しい伝票では選べない。</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>締日から入金予定日（請求書の支払期限）を求める。例：末日締め翌月末払い。</summary>
    /// <param name="closingDate">締日。</param>
    /// <returns>入金予定日。</returns>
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
    /// <param name="closingDate">締日。</param>
    /// <param name="calendar">営業日の判定。</param>
    /// <param name="companyDefault">得意先が指定しない場合の、休日の扱い。</param>
    /// <returns>休日を調整した入金予定日。</returns>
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
