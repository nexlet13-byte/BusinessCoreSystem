using BusinessCore.Domain.Common;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Masters;

/// <summary>得意先マスタ。</summary>
public class Customer : AuditableEntity
{
    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? NameKana { get; set; }

    /// <summary>帳票の敬称（御中／様）。</summary>
    public string Honorific { get; set; } = "御中";

    public string? PostalCode { get; set; }

    public string? Address { get; set; }

    public string? Phone { get; set; }

    /// <summary>締日（<see cref="Masters.ClosingDay"/> の値）。</summary>
    public int ClosingDayValue { get; set; } = ClosingDay.EndOfMonthValue;

    public ClosingDay ClosingDay => new(ClosingDayValue);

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

    public bool IsActive { get; set; } = true;

    /// <summary>締日から入金予定日（請求書の支払期限）を求める。例：末日締め翌月末払い。</summary>
    public DateOnly PaymentDueDateFor(DateOnly closingDate)
    {
        var month = closingDate.AddMonths(PaymentMonthOffset);
        return new ClosingDay(PaymentDayValue).ClosingDateOf(month.Year, month.Month);
    }
}
