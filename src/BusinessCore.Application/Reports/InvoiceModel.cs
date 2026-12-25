using BusinessCore.Domain.Billing;

namespace BusinessCore.Application.Reports;

/// <summary>請求明細の伝票。<paramref name="CustomerName"/> は請求先と違う得意先（支店など）の場合だけ。</summary>
/// <param name="SlipNumber">伝票番号。</param>
/// <param name="SalesDate">売上日。</param>
/// <param name="CustomerName">得意先名（請求先と違う場合だけ）。</param>
/// <param name="Lines">明細。</param>
public sealed record InvoiceModelSlip(string SlipNumber, DateOnly SalesDate, string? CustomerName, IReadOnlyList<DeliveryNoteLine> Lines);

/// <summary>請求書に印字する入金。</summary>
/// <param name="ReceiptDate">入金日。</param>
/// <param name="Description">内容。</param>
/// <param name="Amount">金額。</param>
/// <param name="IsAdjustment">入金ではなく調整（貸倒れ）の行か。得意先に渡す書類には「御入金」と書かず、「調整」として載せる。</param>
public sealed record InvoiceModelReceipt(DateOnly ReceiptDate, string Description, decimal Amount, bool IsAdjustment = false);

/// <summary>請求書に1行で印字する、移行前の売上（開始残高を載せた請求書だけ）。</summary>
/// <param name="From">期間の開始日。</param>
/// <param name="To">期間の終了日。</param>
/// <param name="Sales">売上（税込）。</param>
public sealed record InvoiceModelMigration(DateOnly From, DateOnly To, decimal Sales);

/// <summary>請求書（繰越方式）に印字する内容。</summary>
/// <param name="InvoiceNumber">請求書番号。</param>
/// <param name="ClosingDate">締日。</param>
/// <param name="PeriodFrom">締め期間の開始日。</param>
/// <param name="DueDate">支払期限。</param>
/// <param name="CustomerCode">得意先コード。</param>
/// <param name="CustomerName">得意先名。</param>
/// <param name="Honorific">敬称。</param>
/// <param name="CustomerPostalCode">郵便番号。</param>
/// <param name="CustomerAddress">住所。</param>
/// <param name="Issuer">発行者。</param>
/// <param name="BankAccount">振込先。</param>
/// <param name="StaffName">担当者名。</param>
/// <param name="PreviousAmount">前回請求額。</param>
/// <param name="ReceiptAmount">入金額。</param>
/// <param name="CarriedOver">繰越額。</param>
/// <param name="SalesAmount">売上（税抜）。</param>
/// <param name="TaxAmount">消費税額。</param>
/// <param name="BilledAmount">今回請求額。</param>
/// <param name="Slips">伝票。</param>
/// <param name="Receipts">入金。</param>
/// <param name="Taxes">税率ごとの金額。</param>
/// <param name="TaxBasis">消費税の根拠。</param>
/// <param name="Seals">印影。</param>
/// <param name="Migration">移行前の売上。なければ null。</param>
public sealed record InvoiceModel(
    string InvoiceNumber, DateOnly ClosingDate, DateOnly? PeriodFrom, DateOnly DueDate,
    string CustomerCode, string CustomerName, string Honorific, string? CustomerPostalCode, string? CustomerAddress,
    DeliveryNoteIssuer Issuer, string? BankAccount, string? StaffName,
    decimal PreviousAmount, decimal ReceiptAmount, decimal CarriedOver, decimal SalesAmount, decimal TaxAmount, decimal BilledAmount,
    IReadOnlyList<InvoiceModelSlip> Slips, IReadOnlyList<InvoiceModelReceipt> Receipts, IReadOnlyList<DeliveryNoteTax> Taxes,
    InvoiceTaxBasis TaxBasis, DeliveryNoteSeals Seals, InvoiceModelMigration? Migration = null)
{
    /// <summary>内税（税込単価）の明細があるか。</summary>
    public bool HasInclusiveLines => Slips.Any(s => s.Lines.Any(l => l.IsTaxInclusive));
}

/// <summary>請求書の PDF を作る。</summary>
public interface IInvoiceRenderer
{
    /// <summary>請求書を PDF にする。</summary>
    /// <param name="model">請求書の内容。</param>
    /// <returns>PDF のバイト列。</returns>
    byte[] Render(InvoiceModel model);

    /// <summary>複数の請求書を、1つの PDF にまとめる。ページ番号は請求書ごとに振る。</summary>
    /// <param name="models">請求書の内容の一覧。</param>
    /// <returns>PDF のバイト列。</returns>
    byte[] Render(IReadOnlyList<InvoiceModel> models);
}
