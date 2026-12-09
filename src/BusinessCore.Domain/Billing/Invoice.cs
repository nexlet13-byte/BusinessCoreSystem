using System.ComponentModel.DataAnnotations;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Billing;

public enum InvoiceStatus
{
    [Display(Name = "発行")]
    Issued = 1,

    [Display(Name = "締め取消")]
    Cancelled = 9,
}

/// <summary>請求書の消費税の根拠。</summary>
public enum InvoiceTaxBasis
{
    /// <summary>すべて請求単位：この請求書が適格請求書。</summary>
    PerInvoice = 1,

    /// <summary>すべて伝票単位：納品書が適格請求書。</summary>
    PerSlip = 2,

    /// <summary>明細単位や、複数の計算単位が混ざる。</summary>
    Other = 3,
}

/// <summary>請求書の税率ごとの金額と消費税。</summary>
public class InvoiceTax
{
    public int Id { get; set; }

    public int InvoiceId { get; set; }

    public TaxCategory TaxCategory { get; set; }

    public decimal TaxRate { get; set; }

    public decimal AmountExcludingTax { get; set; }

    public decimal TaxAmount { get; set; }
}

/// <summary>締めの内容（まだ保存しない計算結果）。画面の確認と、請求書の作成で同じ計算を使う。</summary>
public sealed record ClosingSummary(
    decimal PreviousAmount, decimal ReceiptAmount, decimal SalesAmount, decimal TaxAmount, decimal TaxAdjustment,
    IReadOnlyList<InvoiceTax> Taxes, InvoiceTaxBasis TaxBasis)
{
    public decimal CarriedOver => PreviousAmount - ReceiptAmount;

    public decimal BilledAmount => CarriedOver + SalesAmount + TaxAmount;

    /// <summary>
    /// 締め対象の売上と入金から、繰越方式の請求額を計算する。
    /// 請求単位の売上は、税率ごとに合計してから消費税を1回だけ端数処理し、伝票の税額との差を調整額にする。
    /// 伝票単位と明細単位の売上は、伝票の税額をそのまま合計する。
    /// </summary>
    public static ClosingSummary Calculate(
        decimal previousAmount, IReadOnlyList<SalesSlip> slips, IReadOnlyList<Receipt> receipts, RoundingMode rounding)
    {
        ArgumentNullException.ThrowIfNull(slips);
        ArgumentNullException.ThrowIfNull(receipts);

        var perInvoice = slips.Where(s => s.TaxUnit == TaxCalculationUnit.Invoice).SelectMany(s => s.Taxes).ToList();
        var others = slips.Where(s => s.TaxUnit != TaxCalculationUnit.Invoice).SelectMany(s => s.Taxes).ToList();

        var computed = perInvoice
            .GroupBy(t => (t.TaxCategory, t.TaxRate))
            .Select(g => (g.Key, Amount: g.Sum(t => t.AmountExcludingTax),
                // 消費税調整の行の額は、端数処理した税額にそのまま加える。
                Tax: Rounding.ToYen(g.Sum(t => t.AmountExcludingTax) * g.Key.TaxRate, rounding) + g.Sum(t => t.AdjustmentAmount)))
            .ToList();
        var stored = others
            .GroupBy(t => (t.TaxCategory, t.TaxRate))
            .Select(g => (g.Key, Amount: g.Sum(t => t.AmountExcludingTax), Tax: g.Sum(t => t.TaxAmount)));

        var taxes = computed.Concat(stored)
            .GroupBy(x => x.Key)
            .Select(g => new InvoiceTax
            {
                TaxCategory = g.Key.TaxCategory,
                TaxRate = g.Key.TaxRate,
                AmountExcludingTax = g.Sum(x => x.Amount),
                TaxAmount = g.Sum(x => x.Tax),
            })
            .OrderByDescending(t => t.TaxRate)
            .ToList();

        var units = slips.Select(s => s.TaxUnit).Distinct().ToList();
        var basis = units is [] or [TaxCalculationUnit.Invoice] ? InvoiceTaxBasis.PerInvoice
            : units is [TaxCalculationUnit.Slip] ? InvoiceTaxBasis.PerSlip
            : InvoiceTaxBasis.Other;

        return new ClosingSummary(
            previousAmount,
            receipts.Sum(r => r.Total),
            slips.Sum(s => s.AmountExcludingTax),
            taxes.Sum(t => t.TaxAmount),
            computed.Sum(c => c.Tax) - perInvoice.Sum(t => t.TaxAmount),
            taxes,
            basis);
    }
}

/// <summary>
/// 請求書（繰越方式）。前回請求額から入金を引いた繰越に、締め期間の売上と消費税を加える。
/// 締めを取り消す場合も請求書は削除せず、状態を変えて残す。
/// </summary>
public class Invoice : AuditableEntity
{
    private Invoice()
    {
    }

    public string InvoiceNumber { get; private set; } = string.Empty;

    /// <summary>請求先。</summary>
    public int CustomerId { get; private set; }

    public DateOnly ClosingDate { get; private set; }

    /// <summary>締め期間の開始日（前回の締日の翌日）。初回は null。</summary>
    public DateOnly? PeriodFrom { get; private set; }

    /// <summary>入金予定日（支払期限）。</summary>
    public DateOnly DueDate { get; private set; }

    public bool IsPerTransaction { get; private set; }

    public InvoiceStatus Status { get; private set; } = InvoiceStatus.Issued;

    public decimal PreviousAmount { get; private set; }

    public decimal ReceiptAmount { get; private set; }

    public decimal SalesAmount { get; private set; }

    public decimal TaxAmount { get; private set; }

    /// <summary>請求単位の消費税と、伝票の消費税の合計との差。仕訳で調整する。</summary>
    public decimal TaxAdjustment { get; private set; }

    public InvoiceTaxBasis TaxBasis { get; private set; }

    public decimal CarriedOver => PreviousAmount - ReceiptAmount;

    /// <summary>今回請求額。</summary>
    public decimal BilledAmount => CarriedOver + SalesAmount + TaxAmount;

    public List<InvoiceTax> Taxes { get; private set; } = [];

    /// <summary>消費税の差額の調整仕訳。差がなければ null。</summary>
    public JournalEntry? JournalEntry { get; private set; }

    public int? JournalEntryId { get; private set; }

    /// <summary>締めを取り消したときの、調整仕訳の赤仕訳。</summary>
    public JournalEntry? CancelJournalEntry { get; private set; }

    public int? CancelJournalEntryId { get; private set; }

    /// <summary>
    /// 締めて請求書を作る。対象の売上と入金には、この請求書を関連づける（二重に請求しないため）。
    /// </summary>
    public static Invoice Close(
        string number,
        int customerId,
        DateOnly closingDate,
        DateOnly? periodFrom,
        DateOnly dueDate,
        bool isPerTransaction,
        ClosingSummary summary,
        IReadOnlyList<SalesSlip> slips,
        IReadOnlyList<Receipt> receipts,
        Func<decimal, JournalEntry> createAdjustment)
    {
        ArgumentNullException.ThrowIfNull(summary);
        ArgumentNullException.ThrowIfNull(slips);
        ArgumentNullException.ThrowIfNull(receipts);
        ArgumentNullException.ThrowIfNull(createAdjustment);

        // 締められるのは、売上を計上した（赤伝で打ち消したものを含む）未請求の伝票だけ。未検収・出荷取消の伝票は載せない。
        if (slips.Any(s => s.InvoiceId is not null || s.Invoice is not null || s.BillingDate is null || s.BillingDate > closingDate
                || s.BillingCustomerId != customerId || s.Status is not (SalesSlipStatus.Posted or SalesSlipStatus.Reversed))
            || receipts.Any(r => r.InvoiceId is not null || r.Invoice is not null || r.ReceiptDate > closingDate || r.CustomerId != customerId))
        {
            throw new DomainException("締めの対象にできない売上または入金があります。");
        }

        var invoice = new Invoice
        {
            InvoiceNumber = number,
            CustomerId = customerId,
            ClosingDate = closingDate,
            PeriodFrom = periodFrom,
            DueDate = dueDate,
            IsPerTransaction = isPerTransaction,
            PreviousAmount = summary.PreviousAmount,
            ReceiptAmount = summary.ReceiptAmount,
            SalesAmount = summary.SalesAmount,
            TaxAmount = summary.TaxAmount,
            TaxAdjustment = summary.TaxAdjustment,
            TaxBasis = summary.TaxBasis,
            Taxes = summary.Taxes.ToList(),
        };

        if (invoice.TaxAdjustment != 0)
        {
            invoice.JournalEntry = createAdjustment(invoice.TaxAdjustment);
        }

        foreach (var slip in slips)
        {
            slip.Invoice = invoice;
        }

        foreach (var receipt in receipts)
        {
            receipt.Invoice = invoice;
        }

        return invoice;
    }

    /// <summary>締めを取り消し、売上と入金を未請求に戻す。</summary>
    public void Cancel(
        IReadOnlyList<SalesSlip> slips, IReadOnlyList<Receipt> receipts, Func<JournalEntry, JournalEntry> reverseJournal)
    {
        ArgumentNullException.ThrowIfNull(slips);
        ArgumentNullException.ThrowIfNull(receipts);
        ArgumentNullException.ThrowIfNull(reverseJournal);
        if (Status != InvoiceStatus.Issued)
        {
            throw new DomainException("この請求書の締めは取り消し済みです。");
        }

        Status = InvoiceStatus.Cancelled;
        if (JournalEntry is not null)
        {
            CancelJournalEntry = reverseJournal(JournalEntry);
        }

        foreach (var slip in slips)
        {
            slip.Invoice = null;
            slip.InvoiceId = null;
        }

        foreach (var receipt in receipts)
        {
            receipt.Invoice = null;
            receipt.InvoiceId = null;
        }
    }
}
