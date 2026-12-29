using System.ComponentModel.DataAnnotations;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Purchasing;

/// <summary>仕入返品の状態。値は DB に保存するので変更しない。</summary>
public enum PurchaseReturnStatus
{
    /// <summary>返品済。在庫から出ている。</summary>
    [Display(Name = "返品済")]
    Returned = 1,

    /// <summary>取り消した（在庫と仕訳を戻した）。</summary>
    [Display(Name = "取消")]
    Cancelled = 9,
}

/// <summary>仕入返品の明細に指定する内容。商品名・単位は返品した時点の値を保存する。</summary>
/// <param name="ProductId">商品の Id。</param>
/// <param name="ProductName">品名。</param>
/// <param name="Unit">返品した単位。</param>
/// <param name="BaseUnit">基準単位の名称。</param>
/// <param name="ConversionQuantity">換算数量（返品した単位1つが、基準単位いくつか）。</param>
/// <param name="Quantity">返品する数量（返品した単位）。</param>
/// <param name="UnitPrice">暫定の単価（税抜。返品した単位あたり。買掛金から減らす額の単価）。</param>
/// <param name="TaxCategory">税区分。</param>
public readonly record struct PurchaseReturnLineSpec(
    int ProductId, string ProductName, string Unit, string BaseUnit, decimal ConversionQuantity, decimal Quantity, decimal UnitPrice, TaxCategory TaxCategory);

/// <summary>
/// 仕入返品。仕入先へ商品を返して、その数量を在庫から出す。
/// 買掛金から減らす額は、暫定の単価（入荷と同じ考え方）で決め、在庫から出す額（今の平均単価）との差は仕入価格差異に出す。
/// 仕入先の赤伝（請求書の返品の行）が届いたら、請求書で確定する。誤りは、取り消して登録し直す（変更はできない）。
/// </summary>
public class PurchaseReturn : AuditableEntity
{
    /// <summary>明細の最大行数。</summary>
    public const int MaxLines = 50;

    /// <summary>備考の最大文字数。</summary>
    public const int NoteMaxLength = 200;

    /// <summary>返品番号。</summary>
    public string ReturnNumber { get; private set; } = string.Empty;

    /// <summary>仕入先の Id。</summary>
    public int SupplierId { get; private set; }

    /// <summary>返品する商品を出す倉庫の Id。</summary>
    public int WarehouseId { get; private set; }

    /// <summary>返品日（在庫と仕訳の日付）。</summary>
    public DateOnly ReturnDate { get; private set; }

    /// <summary>備考。</summary>
    public string? Note { get; private set; }

    /// <summary>返品した時点の消費税の端数処理。</summary>
    public RoundingMode TaxRounding { get; private set; } = TradeSettings.Default.TaxRounding;

    /// <summary>返品した時点の金額の端数処理。</summary>
    public RoundingMode AmountRounding { get; private set; } = TradeSettings.Default.AmountRounding;

    /// <summary>状態。</summary>
    public PurchaseReturnStatus Status { get; private set; } = PurchaseReturnStatus.Returned;

    /// <summary>明細。</summary>
    public List<PurchaseReturnLine> Lines { get; private set; } = [];

    /// <summary>仕入（請求書の赤伝）を確定した請求書の Id（空なら未仕入）。</summary>
    public int? SupplierInvoiceId { get; private set; }

    /// <summary>仕入を確定した請求書。</summary>
    public SupplierInvoice? SupplierInvoice { get; private set; }

    /// <summary>返品の仕訳。</summary>
    public JournalEntry? JournalEntry { get; private set; }

    /// <summary>返品の仕訳の Id。</summary>
    public int? JournalEntryId { get; private set; }

    /// <summary>取消の仕訳。</summary>
    public JournalEntry? CancelJournalEntry { get; private set; }

    /// <summary>取消の仕訳の Id。</summary>
    public int? CancelJournalEntryId { get; private set; }

    /// <summary>この返品の計算に使う設定。消費税は伝票ごと（税率ごとに1回）に端数処理する。</summary>
    public TradeSettings Settings => new(TaxCalculationUnit.Slip, TaxRounding, AmountRounding);

    /// <summary>税抜の合計（買掛金から減らす額。暫定の単価で評価）。</summary>
    public decimal AmountExcludingTax => Lines.Sum(l => l.Amount);

    /// <summary>在庫から出した評価額の合計（今の平均単価で払い出した額）。</summary>
    public decimal IssuedAmount => Lines.Sum(l => l.IssuedAmount);

    /// <summary>返品を登録する。在庫から出した評価額と仕訳は、あとから <see cref="RecordIssued"/> と <see cref="AttachJournal"/> で入れる。</summary>
    /// <param name="number">返品番号。</param>
    /// <param name="supplierId">仕入先の Id。</param>
    /// <param name="warehouseId">返品する商品を出す倉庫の Id。</param>
    /// <param name="returnDate">返品日。</param>
    /// <param name="note">備考。</param>
    /// <param name="lines">明細の内容。</param>
    /// <param name="settings">消費税と金額の端数処理の設定。</param>
    /// <returns>登録した返品。</returns>
    /// <exception cref="DomainException">明細がない・多すぎる、明細の内容が正しくない、返品日に税率がない、金額の合計が0のとき。</exception>
    public static PurchaseReturn Register(
        string number, int supplierId, int warehouseId, DateOnly returnDate, string? note, IReadOnlyList<PurchaseReturnLineSpec> lines, TradeSettings settings)
    {
        ArgumentException.ThrowIfNullOrEmpty(number);
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(settings);
        if (lines.Count == 0)
        {
            throw new DomainException("明細を1行以上入力してください。");
        }

        if (lines.Count > MaxLines)
        {
            throw new DomainException($"明細は{MaxLines}行までです。");
        }

        // 返品日に税率がない（制度より前の日付）と、あとで税を計算できない。保存の前に断る。
        foreach (var category in lines.Select(l => l.TaxCategory).Distinct())
        {
            _ = TaxRateTable.Get(category, returnDate);
        }

        for (var i = 0; i < lines.Count; i++)
        {
            Validate(lines[i], i + 1);
        }

        var result = new PurchaseReturn
        {
            ReturnNumber = number, SupplierId = supplierId, WarehouseId = warehouseId, ReturnDate = returnDate,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
            TaxRounding = settings.TaxRounding, AmountRounding = settings.AmountRounding,
        };
        for (var i = 0; i < lines.Count; i++)
        {
            var line = new PurchaseReturnLine { LineNo = i + 1 };
            line.Apply(lines[i], settings.AmountRounding);
            result.Lines.Add(line);
        }

        if (result.AmountExcludingTax <= 0)
        {
            throw new DomainException("金額の合計が0円の返品は登録できません。数量と単価を確かめてください。");
        }

        return result;
    }

    /// <summary>在庫から出した評価額を、明細に記録する。</summary>
    /// <param name="lineNo">行番号。</param>
    /// <param name="amount">在庫から出した評価額。</param>
    public void RecordIssued(int lineNo, decimal amount) => Lines.Single(l => l.LineNo == lineNo).RecordIssued(amount);

    /// <summary>返品の仕訳を結びつける。</summary>
    /// <param name="journal">返品の仕訳。</param>
    public void AttachJournal(JournalEntry journal) => JournalEntry = journal ?? throw new ArgumentNullException(nameof(journal));

    /// <summary>返品を取り消し、仕訳の赤仕訳を作る（在庫の戻しは呼び出し側で行う）。</summary>
    /// <param name="reverseJournal">赤仕訳を作る処理。</param>
    /// <exception cref="DomainException">取消済み、または仕入を確定しているとき。</exception>
    public void Cancel(Func<JournalEntry, JournalEntry> reverseJournal)
    {
        ArgumentNullException.ThrowIfNull(reverseJournal);
        if (Status != PurchaseReturnStatus.Returned)
        {
            throw new DomainException("この返品は取り消し済みです。");
        }

        if (SupplierInvoiceId != null || SupplierInvoice != null)
        {
            throw new DomainException("仕入を確定した返品は取り消せません。先に、仕入（請求書）の確定を取り消してください。");
        }

        Status = PurchaseReturnStatus.Cancelled;
        CancelJournalEntry = reverseJournal(JournalEntry!);
    }

    /// <summary>仕入の確定（請求書）に結びつける。</summary>
    /// <param name="invoice">確定する請求書。</param>
    /// <exception cref="DomainException">取消済み、またはすでに仕入を確定しているとき。</exception>
    public void AttachInvoice(SupplierInvoice invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        if (Status != PurchaseReturnStatus.Returned || SupplierInvoiceId != null || SupplierInvoice != null)
        {
            throw new DomainException("この返品は、取り消し済みか、すでに仕入を確定しています。");
        }

        SupplierInvoice = invoice;
    }

    /// <summary>仕入の確定を外して、未仕入に戻す（請求書の取消）。</summary>
    public void DetachInvoice()
    {
        SupplierInvoice = null;
        SupplierInvoiceId = null;
    }

    /// <summary>返品の税率ごとの消費税（暫定。金額はプラスで、買掛金から減らす側）。</summary>
    /// <returns>税率ごとの金額と消費税。</returns>
    public IReadOnlyList<SalesTaxLine> CalculateTax()
        => SalesTax.Calculate(Lines.Select(l => new TaxableLine(l.Amount, TaxRateTable.Get(l.TaxCategory, ReturnDate))), Settings);

    /// <summary>明細の入力内容を確かめる。</summary>
    /// <param name="line">明細の内容。</param>
    /// <param name="lineNo">行番号。</param>
    private static void Validate(PurchaseReturnLineSpec line, int lineNo)
    {
        if (line.Quantity <= 0 || decimal.Round(line.Quantity, 2) != line.Quantity)
        {
            throw new DomainException($"{lineNo}行目：返品数量は0より大きい、小数第2位までの値にしてください。");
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

/// <summary>仕入返品の明細。</summary>
public class PurchaseReturnLine
{
    /// <summary>主キー。</summary>
    public int Id { get; set; }

    /// <summary>返品の Id。</summary>
    public int PurchaseReturnId { get; set; }

    /// <summary>行番号。</summary>
    public int LineNo { get; set; }

    /// <summary>商品の Id。</summary>
    public int ProductId { get; private set; }

    /// <summary>品名（返品した時点）。</summary>
    public string ProductName { get; private set; } = string.Empty;

    /// <summary>返品した単位（ケースなど）。数量と単価はこの単位。</summary>
    public string Unit { get; private set; } = string.Empty;

    /// <summary>基準単位の名称（返品した時点）。</summary>
    public string BaseUnit { get; private set; } = string.Empty;

    /// <summary>換算数量。返品した単位1つが、基準単位いくつか。</summary>
    public decimal ConversionQuantity { get; private set; } = 1;

    /// <summary>返品した数量（返品した単位）。</summary>
    public decimal Quantity { get; private set; }

    /// <summary>在庫から出す数量（基準単位）。</summary>
    public decimal BaseQuantity => Quantity * ConversionQuantity;

    /// <summary>暫定の単価（税抜。返品した単位あたり）。</summary>
    public decimal UnitPrice { get; private set; }

    /// <summary>消費税の税区分。</summary>
    public TaxCategory TaxCategory { get; private set; }

    /// <summary>金額（税抜。円）。買掛金から減らす額。数量×単価の円未満を、設定で端数処理した値。</summary>
    public decimal Amount { get; private set; }

    /// <summary>在庫から出した評価額（円）。今の平均単価で払い出した額。</summary>
    public decimal IssuedAmount { get; private set; }

    /// <summary>入力内容を明細に反映して、金額を計算する。</summary>
    /// <param name="spec">入力された明細の内容。</param>
    /// <param name="rounding">金額の端数処理方法。</param>
    internal void Apply(PurchaseReturnLineSpec spec, RoundingMode rounding)
    {
        ProductId = spec.ProductId;
        ProductName = spec.ProductName;
        Unit = spec.Unit;
        BaseUnit = spec.BaseUnit;
        ConversionQuantity = spec.ConversionQuantity;
        Quantity = spec.Quantity;
        UnitPrice = spec.UnitPrice;
        TaxCategory = spec.TaxCategory;
        Amount = Rounding.ToYen(spec.Quantity * spec.UnitPrice, rounding);
    }

    /// <summary>在庫から出した評価額を記録する。</summary>
    /// <param name="amount">在庫から出した評価額。</param>
    internal void RecordIssued(decimal amount) => IssuedAmount = amount;
}
