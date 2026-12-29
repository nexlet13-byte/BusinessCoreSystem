using System.ComponentModel.DataAnnotations;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Purchasing;

/// <summary>入荷の状態。値は DB に保存するので変更しない。</summary>
public enum ReceivingStatus
{
    /// <summary>入荷済。在庫に入っている。</summary>
    [Display(Name = "入荷済")]
    Received = 1,

    /// <summary>取り消した（在庫と仕訳を戻した）。</summary>
    [Display(Name = "取消")]
    Cancelled = 9,
}

/// <summary>入荷の明細に指定する内容。商品名・単位は入荷した時点の値を保存する。</summary>
/// <param name="PurchaseOrderLineId">元の発注明細の Id（発注のない入荷は null）。</param>
/// <param name="ProductId">商品の Id。</param>
/// <param name="ProductName">品名。</param>
/// <param name="Unit">入荷した単位。</param>
/// <param name="BaseUnit">基準単位の名称。</param>
/// <param name="ConversionQuantity">換算数量（入荷した単位1つが、基準単位いくつか）。</param>
/// <param name="Quantity">納品された数量（入荷した単位）。</param>
/// <param name="RejectedQuantity">検品で不合格にした数量（入荷した単位）。</param>
/// <param name="UnitPrice">暫定の単価（税抜。入荷した単位あたり）。</param>
/// <param name="TaxCategory">税区分。</param>
public readonly record struct ReceivingLineSpec(
    int? PurchaseOrderLineId, int ProductId, string ProductName, string Unit, string BaseUnit, decimal ConversionQuantity, decimal Quantity,
    decimal RejectedQuantity, decimal UnitPrice, TaxCategory TaxCategory);

/// <summary>
/// 入荷。仕入先から届いた商品を検品して、合格した数量を在庫に入れる（検収基準）。
/// 金額は、仕入先の請求書が来るまで分からないので、発注の単価（発注のない入荷は商品の原価単価）で暫定に評価し、
/// 仕訳「商品・仮払消費税／買掛金」を作る。誤りは、取り消して登録し直す（変更はできない）。
/// </summary>
public class Receiving : AuditableEntity
{
    /// <summary>明細の最大行数。</summary>
    public const int MaxLines = 50;

    /// <summary>備考の最大文字数。</summary>
    public const int NoteMaxLength = 200;

    /// <summary>入荷番号。</summary>
    public string ReceivingNumber { get; private set; } = string.Empty;

    /// <summary>仕入先の Id。</summary>
    public int SupplierId { get; private set; }

    /// <summary>入荷先の倉庫の Id。</summary>
    public int WarehouseId { get; private set; }

    /// <summary>入荷日（在庫と仕訳の日付）。</summary>
    public DateOnly ReceivingDate { get; private set; }

    /// <summary>備考。</summary>
    public string? Note { get; private set; }

    /// <summary>入荷した時点の消費税の端数処理（仕入先の指定、なければ会社の設定）。</summary>
    public RoundingMode TaxRounding { get; private set; } = TradeSettings.Default.TaxRounding;

    /// <summary>入荷した時点の金額の端数処理。</summary>
    public RoundingMode AmountRounding { get; private set; } = TradeSettings.Default.AmountRounding;

    /// <summary>状態。</summary>
    public ReceivingStatus Status { get; private set; } = ReceivingStatus.Received;

    /// <summary>明細。</summary>
    public List<ReceivingLine> Lines { get; private set; } = [];

    /// <summary>仕入を確定した請求書の Id（空なら未仕入）。</summary>
    public int? SupplierInvoiceId { get; private set; }

    /// <summary>仕入を確定した請求書。</summary>
    public SupplierInvoice? SupplierInvoice { get; private set; }

    /// <summary>入荷の仕訳。</summary>
    public JournalEntry? JournalEntry { get; private set; }

    /// <summary>入荷の仕訳の Id。</summary>
    public int? JournalEntryId { get; private set; }

    /// <summary>取消の仕訳。</summary>
    public JournalEntry? CancelJournalEntry { get; private set; }

    /// <summary>取消の仕訳の Id。</summary>
    public int? CancelJournalEntryId { get; private set; }

    /// <summary>この入荷の計算に使う設定。消費税は伝票ごと（税率ごとに1回）に端数処理する。</summary>
    public TradeSettings Settings => new(TaxCalculationUnit.Slip, TaxRounding, AmountRounding);

    /// <summary>税抜の合計（合格した数量の金額。在庫に入る評価額と同じ）。</summary>
    public decimal AmountExcludingTax => Lines.Sum(l => l.Amount);

    /// <summary>入荷を登録する。</summary>
    /// <param name="number">入荷番号。</param>
    /// <param name="supplierId">仕入先の Id。</param>
    /// <param name="warehouseId">入荷先の倉庫の Id。</param>
    /// <param name="receivingDate">入荷日。</param>
    /// <param name="note">備考。</param>
    /// <param name="lines">明細の内容。</param>
    /// <param name="settings">消費税と金額の端数処理の設定。</param>
    /// <param name="createJournal">入荷から仕訳を作る処理。</param>
    /// <returns>登録した入荷。</returns>
    /// <exception cref="DomainException">明細がない・多すぎる、明細の内容が正しくない、入荷日に税率がない、合格した金額の合計が0のとき。</exception>
    public static Receiving Register(
        string number, int supplierId, int warehouseId, DateOnly receivingDate, string? note,
        IReadOnlyList<ReceivingLineSpec> lines, TradeSettings settings, Func<Receiving, JournalEntry> createJournal)
    {
        ArgumentException.ThrowIfNullOrEmpty(number);
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(createJournal);
        if (lines.Count == 0)
        {
            throw new DomainException("明細を1行以上入力してください。");
        }

        if (lines.Count > MaxLines)
        {
            throw new DomainException($"明細は{MaxLines}行までです。");
        }

        // 入荷日に税率がない（制度より前の日付）と、あとで税を計算できない。保存の前に断る。
        foreach (var category in lines.Select(l => l.TaxCategory).Distinct())
        {
            _ = TaxRateTable.Get(category, receivingDate);
        }

        for (var i = 0; i < lines.Count; i++)
        {
            Validate(lines[i], i + 1);
        }

        var receiving = new Receiving
        {
            ReceivingNumber = number, SupplierId = supplierId, WarehouseId = warehouseId, ReceivingDate = receivingDate,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
            TaxRounding = settings.TaxRounding, AmountRounding = settings.AmountRounding,
        };
        for (var i = 0; i < lines.Count; i++)
        {
            var line = new ReceivingLine { LineNo = i + 1 };
            line.Apply(lines[i], settings.AmountRounding);
            receiving.Lines.Add(line);
        }

        if (receiving.AmountExcludingTax <= 0)
        {
            throw new DomainException("合格した数量の金額の合計が0円の入荷は登録できません。数量と単価を確かめてください。");
        }

        receiving.JournalEntry = createJournal(receiving);
        return receiving;
    }

    /// <summary>入荷を取り消し、仕訳の赤仕訳を作る（在庫と発注残の戻しは呼び出し側で行う）。</summary>
    /// <param name="reverseJournal">赤仕訳を作る処理。</param>
    /// <exception cref="DomainException">取消済みのとき。</exception>
    public void Cancel(Func<JournalEntry, JournalEntry> reverseJournal)
    {
        ArgumentNullException.ThrowIfNull(reverseJournal);
        if (Status != ReceivingStatus.Received)
        {
            throw new DomainException("この入荷は取り消し済みです。");
        }

        if (SupplierInvoiceId != null || SupplierInvoice != null)
        {
            throw new DomainException("仕入を確定した入荷は取り消せません。先に、仕入（請求書）の確定を取り消してください。");
        }

        Status = ReceivingStatus.Cancelled;
        CancelJournalEntry = reverseJournal(JournalEntry!);
    }

    /// <summary>仕入の確定（請求書）に結びつける。</summary>
    /// <param name="invoice">確定する請求書。</param>
    /// <exception cref="DomainException">取消済み、またはすでに仕入を確定しているとき。</exception>
    public void AttachInvoice(SupplierInvoice invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        if (Status != ReceivingStatus.Received || SupplierInvoiceId != null || SupplierInvoice != null)
        {
            throw new DomainException("この入荷は、取り消し済みか、すでに仕入を確定しています。");
        }

        SupplierInvoice = invoice;
    }

    /// <summary>仕入の確定を外して、未仕入に戻す（請求書の取消）。</summary>
    public void DetachInvoice()
    {
        SupplierInvoice = null;
        SupplierInvoiceId = null;
    }

    /// <summary>入荷の税率ごとの消費税（暫定）。</summary>
    /// <returns>税率ごとの金額と消費税。</returns>
    public IReadOnlyList<SalesTaxLine> CalculateTax()
        => SalesTax.Calculate(Lines.Select(l => new TaxableLine(l.Amount, TaxRateTable.Get(l.TaxCategory, ReceivingDate))), Settings);

    /// <summary>明細の入力内容を確かめる。</summary>
    /// <param name="line">明細の内容。</param>
    /// <param name="lineNo">行番号。</param>
    private static void Validate(ReceivingLineSpec line, int lineNo)
    {
        if (line.Quantity <= 0 || decimal.Round(line.Quantity, 2) != line.Quantity)
        {
            throw new DomainException($"{lineNo}行目：納品数量は0より大きい、小数第2位までの値にしてください。");
        }

        if (line.RejectedQuantity < 0 || line.RejectedQuantity > line.Quantity || decimal.Round(line.RejectedQuantity, 2) != line.RejectedQuantity)
        {
            throw new DomainException($"{lineNo}行目：不合格数量は、0以上で納品数量以下の、小数第2位までの値にしてください。");
        }

        if (line.UnitPrice < 0 || decimal.Round(line.UnitPrice, ProductUnit.PurchasePriceDecimalPlaces) != line.UnitPrice)
        {
            throw new DomainException($"{lineNo}行目：単価は0以上の、小数第{ProductUnit.PurchasePriceDecimalPlaces}位までの値にしてください。");
        }

        if (line.ConversionQuantity <= 0 || line.ConversionQuantity > ProductUnit.MaxConversion
            || decimal.Round(line.ConversionQuantity, ProductUnit.ConversionDecimalPlaces) != line.ConversionQuantity)
        {
            throw new DomainException($"{lineNo}行目：換算数量は0より大きい、小数第{ProductUnit.ConversionDecimalPlaces}位までの値にしてください。");
        }

        if (!TaxCategoryRules.ForProduct.Contains(line.TaxCategory))
        {
            throw new DomainException($"{lineNo}行目：仕入に使えない税区分です。");
        }
    }
}

/// <summary>入荷明細。</summary>
public class ReceivingLine
{
    /// <summary>主キー。</summary>
    public int Id { get; set; }

    /// <summary>入荷の Id。</summary>
    public int ReceivingId { get; set; }

    /// <summary>行番号。</summary>
    public int LineNo { get; set; }

    /// <summary>元の発注明細の Id（発注のない入荷は null）。</summary>
    public int? PurchaseOrderLineId { get; private set; }

    /// <summary>商品の Id。</summary>
    public int ProductId { get; private set; }

    /// <summary>品名（入荷した時点）。</summary>
    public string ProductName { get; private set; } = string.Empty;

    /// <summary>入荷した単位（ケースなど）。数量と単価はこの単位。</summary>
    public string Unit { get; private set; } = string.Empty;

    /// <summary>基準単位の名称（入荷した時点）。</summary>
    public string BaseUnit { get; private set; } = string.Empty;

    /// <summary>換算数量。入荷した単位1つが、基準単位いくつか。</summary>
    public decimal ConversionQuantity { get; private set; } = 1;

    /// <summary>納品された数量（入荷した単位）。</summary>
    public decimal Quantity { get; private set; }

    /// <summary>不合格にした数量（入荷した単位）。在庫には入らず、発注残に戻る。</summary>
    public decimal RejectedQuantity { get; private set; }

    /// <summary>合格した数量（入荷した単位）。</summary>
    public decimal AcceptedQuantity => Quantity - RejectedQuantity;

    /// <summary>在庫に入れる数量（合格した数量。基準単位）。</summary>
    public decimal BaseAcceptedQuantity => AcceptedQuantity * ConversionQuantity;

    /// <summary>暫定の単価（税抜。入荷した単位あたり）。</summary>
    public decimal UnitPrice { get; private set; }

    /// <summary>消費税の税区分。</summary>
    public TaxCategory TaxCategory { get; private set; }

    /// <summary>金額（税抜。円）。合格した数量×単価の円未満を、設定で端数処理した値。在庫に入る評価額と同じ。</summary>
    public decimal Amount { get; private set; }

    /// <summary>入力内容を明細に反映して、金額を計算する。</summary>
    /// <param name="spec">入力された明細の内容。</param>
    /// <param name="rounding">金額の端数処理方法。</param>
    internal void Apply(ReceivingLineSpec spec, RoundingMode rounding)
    {
        PurchaseOrderLineId = spec.PurchaseOrderLineId;
        ProductId = spec.ProductId;
        ProductName = spec.ProductName;
        Unit = spec.Unit;
        BaseUnit = spec.BaseUnit;
        ConversionQuantity = spec.ConversionQuantity;
        Quantity = spec.Quantity;
        RejectedQuantity = spec.RejectedQuantity;
        UnitPrice = spec.UnitPrice;
        TaxCategory = spec.TaxCategory;
        Amount = Rounding.ToYen(AcceptedQuantity * spec.UnitPrice, rounding);
    }
}
