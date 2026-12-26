using BusinessCore.Domain.Common;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Masters;

/// <summary>自社情報（帳票の発行者欄）。1件だけ持つ。</summary>
public class CompanyProfile : AuditableEntity
{
    /// <summary>会社名。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>会社名のカナ。</summary>
    public string? NameKana { get; set; }

    /// <summary>代表者の役職（例：代表取締役）。</summary>
    public string? RepresentativeTitle { get; set; }

    /// <summary>代表者の氏名。</summary>
    public string? RepresentativeName { get; set; }

    /// <summary>適格請求書発行事業者の登録番号。</summary>
    public string InvoiceRegistrationNumber { get; set; } = string.Empty;

    /// <summary>郵便番号。</summary>
    public string? PostalCode { get; set; }

    /// <summary>住所。</summary>
    public string? Address { get; set; }

    /// <summary>住所の2行目（建物名など）。</summary>
    public string? Address2 { get; set; }

    /// <summary>電話番号。</summary>
    public string? Phone { get; set; }

    /// <summary>FAX番号。</summary>
    public string? Fax { get; set; }

    /// <summary>メールアドレス。</summary>
    public string? Email { get; set; }

    /// <summary>振込先（請求書に印字する）。</summary>
    public string? BankAccount { get; set; }

    /// <summary>消費税の端数処理方法。</summary>
    public RoundingMode TaxRounding { get; set; } = RoundingMode.Floor;

    /// <summary>消費税の端数処理をする単位。</summary>
    public TaxCalculationUnit TaxCalculationUnit { get; set; } = TaxCalculationUnit.Invoice;

    /// <summary>金額（数量×単価）の円未満の端数処理。</summary>
    public RoundingMode AmountRounding { get; set; } = RoundingMode.Floor;

    /// <summary>入金予定日が休日の場合の扱い（得意先が指定しない場合に使う）。</summary>
    public HolidayAdjustment HolidayAdjustment { get; set; } = HolidayAdjustment.Next;

    /// <summary>決算月（1〜12）。</summary>
    public int FiscalClosingMonth { get; set; } = 3;

    /// <summary>帳票の印影欄の形式（得意先が指定しない場合に使う）。</summary>
    public ReportSealLayout SealLayout { get; set; } = ReportSealLayout.CompanySealOnly;

    /// <summary>既定の倉庫（倉庫マスタの Id）。入荷などの倉庫の初期値。未設定は null。</summary>
    public int? DefaultWarehouseId { get; set; }

    /// <summary>社印の画像。</summary>
    public int? SealImageId { get; set; }
}
