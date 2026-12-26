using BusinessCore.Domain.Common;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Masters;

/// <summary>仕入先マスタ。締日・支払日の持ち方は、得意先と同じ（締日から支払日を求める）。</summary>
public class Supplier : AuditableEntity, IActivatable
{
    /// <summary>仕入先コードの最大文字数。</summary>
    public const int CodeMaxLength = 10;

    /// <summary>仕入先名の最大文字数。</summary>
    public const int NameMaxLength = 100;

    /// <summary>仕入先コード。</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>仕入先名。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>仕入先名のカナ。</summary>
    public string? NameKana { get; set; }

    /// <summary>適格請求書発行事業者の登録番号（T＋13桁）。登録のない仕入先は空。</summary>
    public string? InvoiceRegistrationNumber { get; set; }

    /// <summary>仕入先の締日（<see cref="ClosingDay"/> の値。1〜28、99=末日）。</summary>
    public int ClosingDayValue { get; set; } = ClosingDay.EndOfMonthValue;

    /// <summary>支払月（0=当月, 1=翌月, 2=翌々月）。</summary>
    public int PaymentMonthOffset { get; set; } = 1;

    /// <summary>支払日（1〜28、99=末日）。</summary>
    public int PaymentDayValue { get; set; } = ClosingDay.EndOfMonthValue;

    /// <summary>消費税の端数処理。null は指定なし（会社の設定）。</summary>
    public RoundingMode? TaxRounding { get; set; }

    /// <summary>有効かどうか。無効にした仕入先は、新しい伝票では選べない。</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>締日から支払予定日（請求書の支払期日の初期値）を求める。例：末日締め翌月末払い。</summary>
    /// <param name="closingDate">締日。</param>
    /// <returns>支払予定日。</returns>
    public DateOnly PaymentDueDateFor(DateOnly closingDate)
    {
        var month = closingDate.AddMonths(PaymentMonthOffset);
        return new ClosingDay(PaymentDayValue).ClosingDateOf(month.Year, month.Month);
    }

    /// <summary>支払条件に矛盾がないことを確認する。保存の前に呼ぶ。</summary>
    public void NormalizeTerms()
    {
        // 当月払いは、締日以降の日でなければならない。
        if (PaymentMonthOffset == 0 && PaymentDayValue < ClosingDayValue)
        {
            throw new DomainException("当月払いの支払日が締日より前になります。支払月か支払日を見直してください。");
        }
    }
}
