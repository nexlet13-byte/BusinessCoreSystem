using BusinessCore.Domain.Tax;

namespace BusinessCore.Application.Reports;

/// <summary>帳票の発行者欄（会社）。</summary>
/// <param name="Name">会社名。</param>
/// <param name="RegistrationNumber">登録番号（適格請求書でない場合は null）。</param>
/// <param name="Representative">代表者の役職と氏名。</param>
/// <param name="PostalCode">郵便番号。</param>
/// <param name="Address">住所。</param>
/// <param name="Address2">住所の2行目。</param>
/// <param name="Phone">電話番号。</param>
/// <param name="Fax">FAX番号。</param>
public sealed record DeliveryNoteIssuer(
    string Name, string? RegistrationNumber, string? Representative, string? PostalCode, string? Address, string? Address2,
    string? Phone, string? Fax);

/// <summary>帳票の明細の1行。</summary>
/// <param name="LineNo">行番号。</param>
/// <param name="ProductCode">商品コード。</param>
/// <param name="ProductName">品名。</param>
/// <param name="Quantity">数量。</param>
/// <param name="Unit">単位。</param>
/// <param name="UnitPrice">単価。</param>
/// <param name="Amount">金額。</param>
/// <param name="IsReducedRate">軽減税率の対象か。</param>
public sealed record DeliveryNoteLine(
    int LineNo, string ProductCode, string ProductName, decimal Quantity, string Unit, decimal UnitPrice, decimal Amount,
    bool IsReducedRate)
{
    /// <summary>金額調整・消費税調整の行（数量と単価を印字しない）。</summary>
    public bool IsAdjustment { get; init; }

    /// <summary>単価・金額が税込（内税）の行か。帳票では「内」を付ける。</summary>
    public bool IsTaxInclusive { get; init; }

    /// <summary>帳票に印字する品名。軽減税率の行は「※」、内税の行は「内」を、続けて付ける。</summary>
    public string PrintedName
        => string.Join(' ', new[] { ProductName, IsReducedRate ? "※" : null, IsTaxInclusive ? "内" : null }.OfType<string>());
}

/// <summary>帳票の税率ごとの金額。</summary>
/// <param name="AmountLabel">内訳の見出し（「10% 対象」「免税 金額」など。<see cref="TaxRate.AmountLabel"/>）。</param>
/// <param name="AmountExcludingTax">税抜金額。</param>
/// <param name="TaxAmount">消費税額。</param>
/// <param name="IsTaxable">消費税額を計算する区分（標準・軽減）か。false なら、帳票の消費税の欄は空欄にする。</param>
public sealed record DeliveryNoteTax(string AmountLabel, decimal AmountExcludingTax, decimal TaxAmount, bool IsTaxable)
{
    /// <summary>この税率に内税（税込単価）の明細があるか。あれば、帳票には税込額と、そのうちの消費税額を印字する。</summary>
    public bool IsInclusive { get; init; }

    /// <summary>帳票の金額の欄に印字する額。内税のある税率は税込額（税抜金額＋消費税額）、そうでなければ税抜金額。</summary>
    public decimal PrintedAmount => IsInclusive ? AmountExcludingTax + TaxAmount : AmountExcludingTax;

    /// <summary>帳票の消費税の欄に印字する文字。消費税を計算しない区分は空、内税のある税率は「うち」を付ける（税込額に含まれる額のため）。</summary>
    public string PrintedTax => !IsTaxable ? string.Empty : IsInclusive ? $"うち {TaxAmount:N0}" : TaxAmount.ToString("N0");

    /// <summary>税区分と税率から、帳票の内訳の1行を作る。</summary>
    /// <param name="category">税区分。</param>
    /// <param name="rate">税率（0.10 は10%）。</param>
    /// <param name="amountExcludingTax">税抜金額。</param>
    /// <param name="taxAmount">消費税額。</param>
    /// <param name="inclusiveAmount">内税（税込単価）の明細の金額の合計（税込）。内税の明細がなければ0。</param>
    /// <returns>帳票の内訳の1行。</returns>
    public static DeliveryNoteTax From(
        TaxCategory category, decimal rate, decimal amountExcludingTax, decimal taxAmount, decimal inclusiveAmount = 0)
    {
        var inclusive = inclusiveAmount != 0;
        var label = new TaxRate(category, rate).AmountLabel;
        return new(inclusive ? $"{label}（税込）" : label, amountExcludingTax, taxAmount, category.IsTaxable())
        {
            IsInclusive = inclusive,
        };
    }
}

/// <summary>印影欄。<paramref name="StaffBox"/> が true なら担当者印の枠を出す（画像がなければ空欄）。</summary>
/// <param name="Company">社印の画像。</param>
/// <param name="StaffBox">担当者印の枠を出すか。</param>
/// <param name="Staff">担当者印の画像。</param>
public sealed record DeliveryNoteSeals(byte[]? Company, bool StaffBox, byte[]? Staff);

/// <summary>納品書・納品書（控）・受領書に印字する内容。</summary>
/// <param name="IsQualifiedInvoice">消費税の計算単位が「伝票」の場合、納品書が適格請求書になる。</param>
/// <param name="SlipNumber">伝票番号。</param>
/// <param name="OrderNumber">受注番号。</param>
/// <param name="ShipmentDate">帳票に印字する日付（納品日）。</param>
/// <param name="CustomerCode">得意先コード。</param>
/// <param name="CustomerName">得意先名。</param>
/// <param name="Honorific">敬称。</param>
/// <param name="CustomerPostalCode">得意先の郵便番号。</param>
/// <param name="CustomerAddress">得意先の住所。</param>
/// <param name="DeliveryName">納入先名。</param>
/// <param name="DeliveryPostalCode">納入先の郵便番号。</param>
/// <param name="DeliveryAddress">納入先の住所。</param>
/// <param name="DeliveryPhone">納入先の電話番号。</param>
/// <param name="Issuer">発行者。</param>
/// <param name="StaffName">担当者名。</param>
/// <param name="Note">備考。</param>
/// <param name="Lines">明細。</param>
/// <param name="Taxes">税率ごとの金額。</param>
/// <param name="AmountExcludingTax">税抜の合計。</param>
/// <param name="TaxAmount">消費税の合計。</param>
/// <param name="Seals">印影。</param>
public sealed record DeliveryNoteModel(
    string SlipNumber, string OrderNumber, DateOnly ShipmentDate,
    string CustomerCode, string CustomerName, string Honorific, string? CustomerPostalCode, string? CustomerAddress,
    string? DeliveryName, string? DeliveryPostalCode, string? DeliveryAddress, string? DeliveryPhone,
    DeliveryNoteIssuer Issuer, string? StaffName, string? Note,
    IReadOnlyList<DeliveryNoteLine> Lines, IReadOnlyList<DeliveryNoteTax> Taxes,
    decimal AmountExcludingTax, decimal TaxAmount, bool IsQualifiedInvoice, DeliveryNoteSeals Seals)
{
    /// <summary>税込の合計。</summary>
    public decimal AmountIncludingTax => AmountExcludingTax + TaxAmount;

    /// <summary>内税（税込単価）の明細があるか。</summary>
    public bool HasInclusiveLines => Lines.Any(l => l.IsTaxInclusive);
}

/// <summary>納品書の PDF を作る。描画ライブラリはインフラ側にある。</summary>
public interface IDeliveryNoteRenderer
{
    /// <summary>納品書を PDF にする。</summary>
    /// <param name="model">納品書の内容。</param>
    /// <returns>PDF のバイト列。</returns>
    byte[] Render(DeliveryNoteModel model);
}
