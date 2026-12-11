using BusinessCore.Domain.Billing;

namespace BusinessCore.Application.Reports;

/// <summary>請求明細の伝票。<paramref name="CustomerName"/> は請求先と違う得意先（支店など）の場合だけ。</summary>
public sealed record InvoiceModelSlip(string SlipNumber, DateOnly SalesDate, string? CustomerName, IReadOnlyList<DeliveryNoteLine> Lines);

public sealed record InvoiceModelReceipt(DateOnly ReceiptDate, string Description, decimal Amount);

/// <summary>請求書（繰越方式）に印字する内容。</summary>
public sealed record InvoiceModel(
    string InvoiceNumber, DateOnly ClosingDate, DateOnly? PeriodFrom, DateOnly DueDate,
    string CustomerCode, string CustomerName, string Honorific, string? CustomerPostalCode, string? CustomerAddress,
    DeliveryNoteIssuer Issuer, string? BankAccount, string? StaffName,
    decimal PreviousAmount, decimal ReceiptAmount, decimal CarriedOver, decimal SalesAmount, decimal TaxAmount, decimal BilledAmount,
    IReadOnlyList<InvoiceModelSlip> Slips, IReadOnlyList<InvoiceModelReceipt> Receipts, IReadOnlyList<DeliveryNoteTax> Taxes,
    InvoiceTaxBasis TaxBasis, DeliveryNoteSeals Seals);

public interface IInvoiceRenderer
{
    byte[] Render(InvoiceModel model);

    /// <summary>複数の請求書を、1つの PDF にまとめる。ページ番号は請求書ごとに振る。</summary>
    byte[] Render(IReadOnlyList<InvoiceModel> models);
}
