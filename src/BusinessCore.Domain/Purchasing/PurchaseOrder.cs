using System.ComponentModel.DataAnnotations;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Purchasing;

/// <summary>発注の状態。値は DB に保存するので変更しない。</summary>
public enum PurchaseOrderStatus
{
    /// <summary>発注済。入荷がまだない（入荷予定に出る）。</summary>
    [Display(Name = "発注済")]
    Ordered = 1,

    /// <summary>一部入荷。発注数に満たない入荷がある（残りは発注残として、入荷予定に出る）。</summary>
    [Display(Name = "一部入荷")]
    PartiallyReceived = 2,

    /// <summary>入荷完了。発注数をすべて入荷した（入荷予定から消える）。</summary>
    [Display(Name = "入荷完了")]
    Received = 3,

    /// <summary>打ち切り。残りは入荷しないと決めた（入荷予定から消える）。</summary>
    [Display(Name = "打ち切り")]
    Closed = 4,

    /// <summary>取り消した。</summary>
    [Display(Name = "取消")]
    Cancelled = 9,
}

/// <summary>発注の明細に指定する内容。商品名・単位は発注した時点の値を保存する。</summary>
/// <param name="ProductId">商品の Id。</param>
/// <param name="ProductName">品名。</param>
/// <param name="Unit">発注した単位。</param>
/// <param name="BaseUnit">基準単位の名称。</param>
/// <param name="ConversionQuantity">換算数量（発注した単位1つが、基準単位いくつか）。</param>
/// <param name="Quantity">数量（発注した単位）。</param>
/// <param name="UnitPrice">単価（税抜。発注した単位あたり）。</param>
/// <param name="TaxCategory">税区分。</param>
public readonly record struct PurchaseOrderLineSpec(
    int ProductId, string ProductName, string Unit, string BaseUnit, decimal ConversionQuantity, decimal Quantity, decimal UnitPrice,
    TaxCategory TaxCategory);

/// <summary>
/// 発注。仕入先への注文で、簿記上の取引ではない（資産・負債が動かない）ので、仕訳は作らない。
/// 仕訳と在庫は、入荷したときに作る。発注残のある明細は、入荷予定として一覧に出る。
/// </summary>
public class PurchaseOrder : AuditableEntity
{
    /// <summary>明細の最大行数。</summary>
    public const int MaxLines = 50;

    /// <summary>備考の最大文字数。</summary>
    public const int NoteMaxLength = 200;

    /// <summary>発注番号。</summary>
    public string OrderNumber { get; set; } = string.Empty;

    /// <summary>仕入先の Id。</summary>
    public int SupplierId { get; private set; }

    /// <summary>入荷先の倉庫の Id。</summary>
    public int WarehouseId { get; private set; }

    /// <summary>発注日。</summary>
    public DateOnly OrderDate { get; private set; }

    /// <summary>納期（仕入先に伝える入荷の予定日）。</summary>
    public DateOnly? ExpectedDate { get; private set; }

    /// <summary>備考。</summary>
    public string? Note { get; private set; }

    /// <summary>発注した時点の消費税の端数処理（仕入先の指定、なければ会社の設定）。マスタを後で変えても発注の金額が変わらないように保存する。</summary>
    public RoundingMode TaxRounding { get; private set; } = TradeSettings.Default.TaxRounding;

    /// <summary>発注した時点の金額の端数処理。</summary>
    public RoundingMode AmountRounding { get; private set; } = TradeSettings.Default.AmountRounding;

    /// <summary>状態。</summary>
    public PurchaseOrderStatus Status { get; private set; } = PurchaseOrderStatus.Ordered;

    /// <summary>明細。</summary>
    public List<PurchaseOrderLine> Lines { get; private set; } = [];

    /// <summary>この発注の計算に使う設定。消費税は伝票ごと（税率ごとに1回）に端数処理する。</summary>
    public TradeSettings Settings => new(TaxCalculationUnit.Slip, TaxRounding, AmountRounding);

    /// <summary>税抜の合計。</summary>
    public decimal AmountExcludingTax => Lines.Sum(l => l.Amount);

    /// <summary>内容の変更と取消ができるか（発注済のとき）。</summary>
    public bool CanModify => Status == PurchaseOrderStatus.Ordered;

    /// <summary>
    /// 発注の内容を設定する（新規登録と変更で共通）。
    /// </summary>
    /// <param name="supplierId">仕入先の Id。</param>
    /// <param name="warehouseId">入荷先の倉庫の Id。</param>
    /// <param name="orderDate">発注日。</param>
    /// <param name="expectedDate">納期。</param>
    /// <param name="note">備考。</param>
    /// <param name="lines">明細の内容。</param>
    /// <param name="settings">消費税と金額の端数処理の設定。</param>
    /// <exception cref="DomainException">取り消した発注のとき、明細がない・多すぎる、納期が発注日より前、明細の内容が正しくないとき。</exception>
    public void SetContents(
        int supplierId, int warehouseId, DateOnly orderDate, DateOnly? expectedDate, string? note,
        IReadOnlyList<PurchaseOrderLineSpec> lines, TradeSettings settings)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(settings);
        EnsureModifiable("変更");

        if (lines.Count == 0)
        {
            throw new DomainException("明細を1行以上入力してください。");
        }

        if (lines.Count > MaxLines)
        {
            throw new DomainException($"明細は{MaxLines}行までです。");
        }

        // 発注日に税率がない（制度より前の日付）と、あとで税を計算できず、詳細も開けなくなる。保存の前に断る。
        foreach (var category in lines.Select(l => l.TaxCategory).Distinct())
        {
            _ = TaxRateTable.Get(category, orderDate);
        }

        if (expectedDate < orderDate)
        {
            throw new DomainException("納期は発注日以降の日付にしてください。");
        }

        for (var i = 0; i < lines.Count; i++)
        {
            Validate(lines[i], i + 1);
        }

        SupplierId = supplierId;
        WarehouseId = warehouseId;
        OrderDate = orderDate;
        ExpectedDate = expectedDate;
        Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        TaxRounding = settings.TaxRounding;
        AmountRounding = settings.AmountRounding;

        // 既存の明細は行番号ごとに上書きし、増減分だけ追加・削除する。
        for (var i = 0; i < lines.Count; i++)
        {
            if (i == Lines.Count)
            {
                Lines.Add(new PurchaseOrderLine { LineNo = i + 1 });
            }

            Lines[i].Apply(lines[i], AmountRounding);
        }

        Lines.RemoveRange(lines.Count, Lines.Count - lines.Count);
    }

    /// <summary>発注を取り消す。</summary>
    /// <exception cref="DomainException">すでに取り消しているとき、入荷があるとき。</exception>
    public void Cancel()
    {
        EnsureModifiable("取消");
        Status = PurchaseOrderStatus.Cancelled;
    }

    /// <summary>入荷できる状態か（発注済か一部入荷）。</summary>
    public bool CanReceive => Status is PurchaseOrderStatus.Ordered or PurchaseOrderStatus.PartiallyReceived;

    /// <summary>
    /// 入荷した数量を、明細に足す。発注残を超える入荷は断る。状態は、すべての明細が入荷済みなら入荷完了、
    /// 入荷のある明細があれば一部入荷にする。
    /// </summary>
    /// <param name="quantities">明細の Id ごとの、入荷した数量（基準単位。合格した数量）。</param>
    /// <exception cref="DomainException">入荷できない状態のとき、発注残を超えるとき。</exception>
    public void RecordReceipts(IReadOnlyDictionary<int, decimal> quantities)
    {
        ArgumentNullException.ThrowIfNull(quantities);
        if (!CanReceive)
        {
            throw new DomainException($"発注 {OrderNumber} は、取消・入荷完了・打ち切りのいずれかのため、入荷できません。");
        }

        foreach (var (lineId, quantity) in quantities)
        {
            var line = Lines.Single(l => l.Id == lineId);
            if (quantity > line.RemainingQuantity)
            {
                throw new DomainException(
                    $"発注 {OrderNumber} の{line.LineNo}行目：入荷の数量（{quantity:0.#####}{line.BaseUnit}）が、発注残（{line.RemainingQuantity:0.#####}{line.BaseUnit}）を超えています。");
            }

            line.AddReceived(quantity);
        }

        RefreshStatus();
    }

    /// <summary>入荷の取消で、入荷した数量を明細から引き、状態を直す。打ち切りの発注は、打ち切りのまま。</summary>
    /// <param name="quantities">明細の Id ごとの、取り消す数量（基準単位）。</param>
    /// <exception cref="DomainException">入荷した数量より多く引くとき。</exception>
    public void RevertReceipts(IReadOnlyDictionary<int, decimal> quantities)
    {
        ArgumentNullException.ThrowIfNull(quantities);
        foreach (var (lineId, quantity) in quantities)
        {
            Lines.Single(l => l.Id == lineId).AddReceived(-quantity);
        }

        if (Status != PurchaseOrderStatus.Closed)
        {
            RefreshStatus();
        }
    }

    /// <summary>残りは入荷しないことにする（打ち切り）。一部入荷のときだけできる。</summary>
    /// <exception cref="DomainException">一部入荷でないとき。</exception>
    public void Close()
    {
        if (Status != PurchaseOrderStatus.PartiallyReceived)
        {
            throw new DomainException(Status == PurchaseOrderStatus.Closed
                ? "この発注は打ち切り済みです。"
                : "打ち切りできるのは、一部入荷の発注だけです（入荷がない発注は、取り消してください）。");
        }

        Status = PurchaseOrderStatus.Closed;
    }

    /// <summary>入荷した数量から、状態を決め直す。</summary>
    private void RefreshStatus()
    {
        Status = Lines.All(l => l.RemainingQuantity <= 0)
            ? PurchaseOrderStatus.Received
            : Lines.Any(l => l.ReceivedQuantity > 0) ? PurchaseOrderStatus.PartiallyReceived : PurchaseOrderStatus.Ordered;
    }

    /// <summary>発注の税率ごとの消費税。</summary>
    /// <returns>税率ごとの金額と消費税。</returns>
    public IReadOnlyList<SalesTaxLine> CalculateTax()
        => SalesTax.Calculate(Lines.Select(l => new TaxableLine(l.Amount, TaxRateTable.Get(l.TaxCategory, OrderDate))), Settings);

    /// <summary>明細の入力内容を確かめる。</summary>
    /// <param name="line">明細の内容。</param>
    /// <param name="lineNo">行番号。</param>
    private static void Validate(PurchaseOrderLineSpec line, int lineNo)
    {
        if (line.Quantity <= 0)
        {
            throw new DomainException($"{lineNo}行目：数量は0より大きい値にしてください。");
        }

        if (decimal.Round(line.Quantity, 2) != line.Quantity)
        {
            throw new DomainException($"{lineNo}行目：数量は小数第2位までで入力してください。");
        }

        if (line.UnitPrice < 0)
        {
            throw new DomainException($"{lineNo}行目：単価は0以上にしてください。");
        }

        if (decimal.Round(line.UnitPrice, ProductUnit.PurchasePriceDecimalPlaces) != line.UnitPrice)
        {
            throw new DomainException($"{lineNo}行目：単価は小数第{ProductUnit.PurchasePriceDecimalPlaces}位までで入力してください。");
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

    /// <summary>発注済でなければエラーにする。</summary>
    /// <param name="operation">エラーメッセージに入れる操作の名前。</param>
    private void EnsureModifiable(string operation)
    {
        if (!CanModify)
        {
            throw new DomainException(Status == PurchaseOrderStatus.Cancelled
                ? $"取り消した発注は{operation}できません。"
                : $"入荷が始まった発注は{operation}できません。");
        }
    }
}
