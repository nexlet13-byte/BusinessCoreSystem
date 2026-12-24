using System.ComponentModel.DataAnnotations;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Billing;

/// <summary>請求書の状態。</summary>
public enum InvoiceStatus
{
    /// <summary>発行済み。</summary>
    [Display(Name = "発行")]
    Issued = 1,

    /// <summary>締めを取り消した。</summary>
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
    /// <summary>主キー。</summary>
    public int Id { get; set; }

    /// <summary>請求書の Id。</summary>
    public int InvoiceId { get; set; }

    /// <summary>税区分。</summary>
    public TaxCategory TaxCategory { get; set; }

    /// <summary>税率（0.10 は10%）。</summary>
    public decimal TaxRate { get; set; }

    /// <summary>この税率の税抜金額（外税の明細の金額＋内税の明細の税込金額－内税の明細に含まれる消費税）。</summary>
    public decimal AmountExcludingTax { get; set; }

    /// <summary>この税率の内税（税込単価）の明細の金額の合計（税込）。内税の明細がなければ0。</summary>
    public decimal InclusiveAmount { get; set; }

    /// <summary>この税率の内税の明細に含まれる消費税額。内税の明細がなければ0。</summary>
    public decimal IncludedTaxAmount { get; set; }

    /// <summary>この税率の外税（税抜単価）の明細の金額の合計（税抜額＋内税の消費税－内税の税込金額）。</summary>
    public decimal ExclusiveAmount => AmountExcludingTax + IncludedTaxAmount - InclusiveAmount;

    /// <summary>この税率の消費税額。</summary>
    public decimal TaxAmount { get; set; }
}

/// <summary>締めの内容（まだ保存しない計算結果）。画面の確認と、請求書の作成で同じ計算を使う。</summary>
/// <param name="PreviousAmount">前回請求額。</param>
/// <param name="ReceiptAmount">締め期間の入金額。</param>
/// <param name="SalesAmount">締め期間の売上（税抜）。</param>
/// <param name="TaxAmount">消費税額。</param>
/// <param name="TaxAdjustment">請求単位の消費税と伝票の消費税の合計との差（ΔT）。</param>
/// <param name="Taxes">税率ごとの金額と消費税。</param>
/// <param name="TaxBasis">消費税の根拠。</param>
/// <param name="Migration">開始残高のうち基準日より後の取引（最初の請求書だけ）。売上と入金の金額に含まれる。</param>
/// <param name="IncludedTaxAdjustment">
/// ΔT のうち、内税の明細に含まれる消費税の差（ΔTi。請求単位の Ti と伝票の Ti の合計との差）。
/// 売上（税抜）が伝票の合計から動いた額で、残り（ΔT－ΔTi）が請求額（売掛金）を動かす。
/// </param>
public sealed record ClosingSummary(
    decimal PreviousAmount, decimal ReceiptAmount, decimal SalesAmount, decimal TaxAmount, decimal TaxAdjustment,
    IReadOnlyList<InvoiceTax> Taxes, InvoiceTaxBasis TaxBasis, OpeningMigration? Migration = null,
    decimal IncludedTaxAdjustment = 0)
{
    /// <summary>繰越額。</summary>
    public decimal CarriedOver => PreviousAmount - ReceiptAmount;

    /// <summary>今回請求額。</summary>
    public decimal BilledAmount => CarriedOver + SalesAmount + TaxAmount;

    /// <summary>
    /// 締め対象の売上と入金から、繰越方式の請求額を計算する。
    /// 請求単位の売上は、税率ごとに合計してから消費税を1回だけ端数処理し、伝票の税額との差を調整額にする。
    /// 伝票単位と明細単位の売上は、伝票の税額をそのまま合計する。
    /// </summary>
    /// <param name="previousAmount">前回請求額。</param>
    /// <param name="slips">締め対象の売上伝票。</param>
    /// <param name="receipts">締め対象の入金。</param>
    /// <param name="rounding">消費税の端数処理方法。</param>
    /// <param name="migration">
    /// 開始残高のうち基準日より後の取引。売上（税込）と入金に加える。消費税は前のシステムで計算済みなので、内訳には含めない。
    /// </param>
    /// <returns>締めの計算結果。</returns>
    public static ClosingSummary Calculate(
        decimal previousAmount, IReadOnlyList<SalesSlip> slips, IReadOnlyList<Receipt> receipts, RoundingMode rounding,
        OpeningMigration? migration = null)
    {
        ArgumentNullException.ThrowIfNull(slips);
        ArgumentNullException.ThrowIfNull(receipts);

        var perInvoice = slips.Where(s => s.TaxUnit == TaxCalculationUnit.Invoice).SelectMany(s => s.Taxes).ToList();
        var others = slips.Where(s => s.TaxUnit != TaxCalculationUnit.Invoice).SelectMany(s => s.Taxes).ToList();

        // 外税分（S）と内税分（G）を合わせて、税率ごとに消費税を1回だけ端数処理する。内税分の消費税（Ti）は G から別に端数処理する。
        var computed = perInvoice
            .GroupBy(t => (t.TaxCategory, t.TaxRate))
            .Select(g =>
            {
                var exclusive = g.Sum(t => t.ExclusiveAmount);
                var inclusive = g.Sum(t => t.InclusiveAmount);
                var rate = g.Key.TaxRate;
                var included = Rounding.ToYen(inclusive * rate / (1 + rate), rounding);
                return (g.Key, Amount: exclusive + inclusive - included, Inclusive: inclusive, Included: included,
                    // 消費税調整の行の額は、端数処理した税額にそのまま加える。
                    Tax: Rounding.ToYen(exclusive * rate + inclusive * rate / (1 + rate), rounding) + g.Sum(t => t.AdjustmentAmount));
            })
            .ToList();
        var stored = others
            .GroupBy(t => (t.TaxCategory, t.TaxRate))
            .Select(g => (g.Key, Amount: g.Sum(t => t.AmountExcludingTax), Inclusive: g.Sum(t => t.InclusiveAmount),
                Included: g.Sum(t => t.IncludedTaxAmount), Tax: g.Sum(t => t.TaxAmount)));

        var taxes = computed.Concat(stored)
            .GroupBy(x => x.Key)
            .Select(g => new InvoiceTax
            {
                TaxCategory = g.Key.TaxCategory,
                TaxRate = g.Key.TaxRate,
                AmountExcludingTax = g.Sum(x => x.Amount),
                InclusiveAmount = g.Sum(x => x.Inclusive),
                IncludedTaxAmount = g.Sum(x => x.Included),
                TaxAmount = g.Sum(x => x.Tax),
            })
            .OrderByDescending(t => t.TaxRate).ThenBy(t => t.TaxCategory)
            .ToList();

        var units = slips.Select(s => s.TaxUnit).Distinct().ToList();
        var basis = units is [] or [TaxCalculationUnit.Invoice] ? InvoiceTaxBasis.PerInvoice
            : units is [TaxCalculationUnit.Slip] ? InvoiceTaxBasis.PerSlip
            : InvoiceTaxBasis.Other;

        return new ClosingSummary(
            previousAmount,
            receipts.Sum(r => r.Total) + (migration?.Receipts ?? 0),
            // 請求単位の売上は、請求単位で計算し直した税抜金額（内税の消費税の端数が、伝票の合計と違うことがある）。
            slips.Sum(s => s.AmountExcludingTax) + (computed.Sum(c => c.Amount) - perInvoice.Sum(t => t.AmountExcludingTax))
                + (migration?.Sales ?? 0),
            taxes.Sum(t => t.TaxAmount),
            computed.Sum(c => c.Tax) - perInvoice.Sum(t => t.TaxAmount),
            taxes,
            basis,
            migration,
            computed.Sum(c => c.Included) - perInvoice.Sum(t => t.IncludedTaxAmount));
    }
}

/// <summary>
/// 請求書（繰越方式）。前回請求額から入金を引いた繰越に、締め期間の売上と消費税を加える。
/// 締めを取り消す場合も請求書は削除せず、状態を変えて残す。
/// </summary>
public class Invoice : AuditableEntity
{
    /// <summary>締めた時点の、請求書に印字するマスタの内容（JSON）。</summary>
    public string? PrintSnapshot { get; private set; }

    /// <summary>請求書に印字するマスタの内容を残す。</summary>
    /// <param name="snapshot">印字する内容（JSON）。</param>
    public void RecordPrintSnapshot(string? snapshot) => PrintSnapshot = snapshot;

    /// <summary>EF Core が読み込むためのコンストラクタ。</summary>
    private Invoice()
    {
    }

    /// <summary>請求書番号。</summary>
    public string InvoiceNumber { get; private set; } = string.Empty;

    /// <summary>請求先。</summary>
    public int CustomerId { get; private set; }

    /// <summary>締日。</summary>
    public DateOnly ClosingDate { get; private set; }

    /// <summary>締め期間の開始日（前回の締日の翌日）。初回は null。</summary>
    public DateOnly? PeriodFrom { get; private set; }

    /// <summary>入金予定日（支払期限）。</summary>
    public DateOnly DueDate { get; private set; }

    /// <summary>都度締めの請求書か。</summary>
    public bool IsPerTransaction { get; private set; }

    /// <summary>請求書の状態。</summary>
    public InvoiceStatus Status { get; private set; } = InvoiceStatus.Issued;

    /// <summary>前回請求額。</summary>
    public decimal PreviousAmount { get; private set; }

    /// <summary>締め期間の入金額。</summary>
    public decimal ReceiptAmount { get; private set; }

    /// <summary>締め期間の売上（税抜）。</summary>
    public decimal SalesAmount { get; private set; }

    /// <summary>消費税額。</summary>
    public decimal TaxAmount { get; private set; }

    /// <summary>請求単位の消費税と、伝票の消費税の合計との差（ΔT）。仕訳で調整する。</summary>
    public decimal TaxAdjustment { get; private set; }

    /// <summary>
    /// <see cref="TaxAdjustment"/> のうち、内税の明細に含まれる消費税の差（ΔTi）。
    /// 売上（税抜）を動かす分で、残り（ΔT－ΔTi）が請求額（売掛金）を動かす。
    /// </summary>
    public decimal IncludedTaxAdjustment { get; private set; }

    /// <summary>消費税の根拠。</summary>
    public InvoiceTaxBasis TaxBasis { get; private set; }

    /// <summary>繰越額。</summary>
    public decimal CarriedOver => PreviousAmount - ReceiptAmount;

    /// <summary>今回請求額。</summary>
    public decimal BilledAmount => CarriedOver + SalesAmount + TaxAmount;

    /// <summary>移行前の期間の開始日（開始残高を載せた請求書だけ）。</summary>
    public DateOnly? MigrationFrom { get; private set; }

    /// <summary>移行前の期間の終了日（開始残高の切替日）。</summary>
    public DateOnly? MigrationTo { get; private set; }

    /// <summary>移行前の売上（税込）。<see cref="SalesAmount"/> に含まれる。</summary>
    public decimal MigrationSales { get; private set; }

    /// <summary>移行前の入金。<see cref="ReceiptAmount"/> に含まれる。</summary>
    public decimal MigrationReceipts { get; private set; }

    /// <summary>税率ごとの金額と消費税。</summary>
    public List<InvoiceTax> Taxes { get; private set; } = [];

    /// <summary>消費税の差額の調整仕訳。差がなければ null。</summary>
    public JournalEntry? JournalEntry { get; private set; }

    /// <summary>調整仕訳の Id。</summary>
    public int? JournalEntryId { get; private set; }

    /// <summary>締めを取り消したときの、調整仕訳の赤仕訳。</summary>
    public JournalEntry? CancelJournalEntry { get; private set; }

    /// <summary>赤仕訳の Id。</summary>
    public int? CancelJournalEntryId { get; private set; }

    /// <summary>
    /// 締めて請求書を作る。対象の売上と入金には、この請求書を関連づける（二重に請求しないため）。
    /// </summary>
    /// <param name="number">請求書番号。</param>
    /// <param name="customerId">請求先の得意先の Id。</param>
    /// <param name="closingDate">締日。</param>
    /// <param name="periodFrom">締め期間の開始日（初回は null）。</param>
    /// <param name="dueDate">入金予定日。</param>
    /// <param name="isPerTransaction">都度締めか。</param>
    /// <param name="summary">締めの計算結果。</param>
    /// <param name="slips">締め対象の売上伝票。</param>
    /// <param name="receipts">締め対象の入金。</param>
    /// <param name="createAdjustment">消費税の調整仕訳を作る処理（内税分の差 ΔTi と、残りの差 ΔTo を受け取る）。</param>
    /// <returns>作成した請求書。</returns>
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
        Func<decimal, decimal, JournalEntry> createAdjustment)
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

        if (summary.Migration is { } migration && closingDate <= migration.To)
        {
            throw new DomainException($"開始残高の切替日（{migration.To:yyyy/MM/dd}）より後の締日で締めてください。");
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
            IncludedTaxAdjustment = summary.IncludedTaxAdjustment,
            TaxBasis = summary.TaxBasis,
            MigrationFrom = summary.Migration?.From,
            MigrationTo = summary.Migration?.To,
            MigrationSales = summary.Migration?.Sales ?? 0,
            MigrationReceipts = summary.Migration?.Receipts ?? 0,
            Taxes = summary.Taxes.ToList(),
        };

        if (invoice.TaxAdjustment != 0 || invoice.IncludedTaxAdjustment != 0)
        {
            invoice.JournalEntry = createAdjustment(invoice.IncludedTaxAdjustment, invoice.TaxAdjustment - invoice.IncludedTaxAdjustment);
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
    /// <param name="slips">この請求書の売上伝票。</param>
    /// <param name="receipts">この請求書の入金。</param>
    /// <param name="reverseJournal">赤仕訳を作る処理。</param>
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
