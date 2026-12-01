namespace BusinessCore.Application.Reports;

/// <summary>帳票の発行者欄（会社）。</summary>
public sealed record DeliveryNoteIssuer(
    string Name, string? RegistrationNumber, string? Representative, string? PostalCode, string? Address, string? Address2,
    string? Phone, string? Fax);

public sealed record DeliveryNoteLine(
    int LineNo, string ProductCode, string ProductName, decimal Quantity, string Unit, decimal UnitPrice, decimal Amount,
    bool IsReducedRate)
{
    /// <summary>金額調整・消費税調整の行（数量と単価を印字しない）。</summary>
    public bool IsAdjustment { get; init; }
}

public sealed record DeliveryNoteTax(string Label, decimal AmountExcludingTax, decimal TaxAmount);

/// <summary>印影欄。<paramref name="StaffBox"/> が true なら担当者印の枠を出す（画像がなければ空欄）。</summary>
public sealed record DeliveryNoteSeals(byte[]? Company, bool StaffBox, byte[]? Staff);

/// <summary>納品書・納品書（控）・受領書に印字する内容。</summary>
/// <param name="IsQualifiedInvoice">消費税の計算単位が「伝票」の場合、納品書が適格請求書になる。</param>
public sealed record DeliveryNoteModel(
    string SlipNumber, string OrderNumber, DateOnly ShipmentDate,
    string CustomerCode, string CustomerName, string Honorific, string? CustomerPostalCode, string? CustomerAddress,
    string? DeliveryName, string? DeliveryPostalCode, string? DeliveryAddress, string? DeliveryPhone,
    DeliveryNoteIssuer Issuer, string? StaffName, string? Note,
    IReadOnlyList<DeliveryNoteLine> Lines, IReadOnlyList<DeliveryNoteTax> Taxes,
    decimal AmountExcludingTax, decimal TaxAmount, bool IsQualifiedInvoice, DeliveryNoteSeals Seals)
{
    public decimal AmountIncludingTax => AmountExcludingTax + TaxAmount;
}

/// <summary>納品書の PDF を作る。描画ライブラリはインフラ側にある。</summary>
public interface IDeliveryNoteRenderer
{
    byte[] Render(DeliveryNoteModel model);
}
