using BusinessCore.Domain.Common;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Masters;

/// <summary>自社情報（帳票の発行者欄）。1件だけ持つ。</summary>
public class CompanyProfile : AuditableEntity
{
    public string Name { get; set; } = string.Empty;

    /// <summary>適格請求書発行事業者の登録番号。</summary>
    public string InvoiceRegistrationNumber { get; set; } = string.Empty;

    public string? PostalCode { get; set; }

    public string? Address { get; set; }

    public string? Phone { get; set; }

    /// <summary>振込先（請求書に印字する）。</summary>
    public string? BankAccount { get; set; }

    /// <summary>消費税の端数処理方法。</summary>
    public RoundingMode TaxRounding { get; set; } = RoundingMode.Floor;
}
