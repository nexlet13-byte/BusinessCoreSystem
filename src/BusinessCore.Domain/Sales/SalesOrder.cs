using System.ComponentModel.DataAnnotations;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Sales;

/// <summary>受注の状態。</summary>
public enum SalesOrderStatus
{
    /// <summary>受注。まだ出荷していない。</summary>
    [Display(Name = "受注")]
    Ordered = 1,

    /// <summary>一部を出荷した。</summary>
    [Display(Name = "一部出荷")]
    PartiallyShipped = 2,

    /// <summary>すべて出荷した。</summary>
    [Display(Name = "出荷済")]
    Shipped = 3,

    /// <summary>受注を取り消した。</summary>
    [Display(Name = "取消")]
    Cancelled = 9,

    /// <summary>出荷せずに、受注残のすべてを失注にした。</summary>
    [Display(Name = "失注")]
    Lost = 5,
}

/// <summary>
/// 受注明細に指定する内容。商品名・単位・税区分は受注した時点の値を保存する。
/// <paramref name="ConversionQuantity"/> は、<paramref name="Unit"/> 1つが基準単位（<paramref name="BaseUnit"/>）いくつか。
/// </summary>
/// <param name="ProductId">商品の Id（品名を直接入力した行は null）。</param>
/// <param name="ProductName">品名。</param>
/// <param name="Unit">受注した単位。</param>
/// <param name="Quantity">数量。</param>
/// <param name="UnitPrice">単価（税込か税抜かは明細の単価の基準）。</param>
/// <param name="TaxCategory">税区分。</param>
/// <param name="Behavior">区分の扱い。</param>
/// <param name="CategoryName">区分の名称。</param>
/// <param name="Amount">直接指定する金額（指定しない場合は null）。</param>
/// <param name="RelatedSlipNumber">調整する元の伝票番号。</param>
/// <param name="ConversionQuantity">換算数量。</param>
/// <param name="BaseUnit">基準単位の名称（省略すると受注した単位）。</param>
/// <param name="IsTaxInclusive">単価が税込（内税）か。課税の区分の明細だけ。</param>
public sealed record SalesOrderLineSpec(
    int? ProductId, string ProductName, string Unit, decimal Quantity, decimal UnitPrice, TaxCategory TaxCategory,
    LineBehavior Behavior = LineBehavior.Normal, string CategoryName = "受注", decimal? Amount = null,
    string? RelatedSlipNumber = null, decimal ConversionQuantity = 1, string? BaseUnit = null,
    bool IsTaxInclusive = false);

/// <summary>
/// 受注。受注は簿記上の取引ではない（資産・負債が動かない）ので、仕訳は作らない。
/// 仕訳は出荷して売上を計上するときに作る。
/// </summary>
public class SalesOrder : AuditableEntity
{
    /// <summary>明細の最大行数。</summary>
    public const int MaxLines = 50;

    /// <summary>受注番号。</summary>
    public string OrderNumber { get; set; } = string.Empty;

    /// <summary>得意先の Id。</summary>
    public int CustomerId { get; private set; }

    /// <summary>受注日。</summary>
    public DateOnly OrderDate { get; private set; }

    /// <summary>希望納期。</summary>
    public DateOnly? RequestedDeliveryDate { get; private set; }

    /// <summary>備考。</summary>
    public string? Note { get; private set; }

    /// <summary>担当者（社員）。担当者印入りの帳票ではこの人の印を使う。</summary>
    public int? StaffEmployeeId { get; private set; }

    /// <summary>出荷元の倉庫（任意）。出荷の画面の倉庫の初期値になる。null は会社マスタの既定の倉庫。</summary>
    public int? WarehouseId { get; private set; }

    /// <summary>担当者の部署。後で異動しても伝票の部署が変わらないように保存する。</summary>
    public int? DepartmentId { get; private set; }

    /// <summary>納入先マスタの Id。直送先や、得意先に納める場合は null。</summary>
    public int? DeliveryDestinationId { get; private set; }

    /// <summary>納入先名。null は得意先に納める。</summary>
    public string? DeliveryName { get; private set; }

    /// <summary>納入先の郵便番号。</summary>
    public string? DeliveryPostalCode { get; private set; }

    /// <summary>納入先の住所。</summary>
    public string? DeliveryAddress { get; private set; }

    /// <summary>納入先の電話番号。</summary>
    public string? DeliveryPhone { get; private set; }

    /// <summary>受注した時点の消費税の計算単位。マスタを後で変えても受注の金額が変わらないように保存する。</summary>
    public TaxCalculationUnit TaxUnit { get; private set; } = TradeSettings.Default.TaxUnit;

    /// <summary>受注した時点の消費税の端数処理。</summary>
    public RoundingMode TaxRounding { get; private set; } = TradeSettings.Default.TaxRounding;

    /// <summary>受注した時点の金額の端数処理。</summary>
    public RoundingMode AmountRounding { get; private set; } = TradeSettings.Default.AmountRounding;

    /// <summary>
    /// 輸出免税の取引か。受注した時点の値を保存する（得意先のマスタを後で変えても変わらない）。
    /// 出荷の伝票は、この値を写す。
    /// </summary>
    public bool IsExportTrade { get; private set; }

    /// <summary>この受注の計算に使う設定。</summary>
    public TradeSettings Settings => new(TaxUnit, TaxRounding, AmountRounding);

    /// <summary>受注の状態。</summary>
    public SalesOrderStatus Status { get; private set; } = SalesOrderStatus.Ordered;

    /// <summary>受注の明細。</summary>
    public List<SalesOrderLine> Lines { get; private set; } = [];

    /// <summary>手入力した消費税額。</summary>
    public List<SalesOrderTaxAdjustment> TaxAdjustments { get; private set; } = [];

    /// <summary>税抜の合計。消費税は設定に従って計算するため、ここには持たない。</summary>
    public decimal AmountExcludingTax => Lines.Sum(l => l.NetAmount);

    /// <summary>出荷が始まる前だけ、内容の変更と取消ができる。</summary>
    public bool CanModify => Status == SalesOrderStatus.Ordered && Lines.All(l => l.LostQuantity == 0);

    /// <summary>
    /// 受注内容を設定する（新規登録と変更で共通）。
    /// <paramref name="settings"/> を省略すると、保存している設定のまま計算する。
    /// </summary>
    /// <param name="customerId">得意先の Id。</param>
    /// <param name="orderDate">受注日。</param>
    /// <param name="requestedDeliveryDate">希望納期。</param>
    /// <param name="note">備考。</param>
    /// <param name="lines">明細の内容。</param>
    /// <param name="settings">税と端数処理の設定。</param>
    /// <param name="isExportTrade">輸出免税の取引か。省略すると、保存している値のまま。</param>
    public void SetContents(
        int customerId,
        DateOnly orderDate,
        DateOnly? requestedDeliveryDate,
        string? note,
        IReadOnlyList<SalesOrderLineSpec> lines,
        TradeSettings? settings = null,
        bool? isExportTrade = null)
    {
        ArgumentNullException.ThrowIfNull(lines);
        EnsureModifiable("変更");

        if (lines.Count == 0)
        {
            throw new DomainException("明細を1行以上入力してください。");
        }

        if (lines.Count > MaxLines)
        {
            throw new DomainException($"明細は{MaxLines}行までです。");
        }

        if (requestedDeliveryDate < orderDate)
        {
            throw new DomainException("希望納期は受注日以降の日付にしてください。");
        }

        for (var i = 0; i < lines.Count; i++)
        {
            Validate(lines[i], i + 1);
        }

        CustomerId = customerId;
        IsExportTrade = isExportTrade ?? IsExportTrade;
        OrderDate = orderDate;
        RequestedDeliveryDate = requestedDeliveryDate;
        Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (settings is not null)
        {
            TaxUnit = settings.TaxUnit;
            TaxRounding = settings.TaxRounding;
            AmountRounding = settings.AmountRounding;
        }

        // 既存の明細は行番号ごとに上書きし、増減分だけ追加・削除する。
        for (var i = 0; i < lines.Count; i++)
        {
            if (i == Lines.Count)
            {
                Lines.Add(new SalesOrderLine { LineNo = i + 1 });
            }

            Lines[i].Apply(lines[i], AmountRounding);
        }

        Lines.RemoveRange(lines.Count, Lines.Count - lines.Count);
        UpdateNetAmounts();
    }

    /// <summary>納入先を設定する。null なら得意先に納める。</summary>
    /// <param name="delivery">納入先（null は得意先に納める）。</param>
    public void SetDelivery(DeliveryInfo? delivery)
    {
        EnsureModifiable("変更");
        DeliveryDestinationId = delivery?.DestinationId;
        DeliveryName = delivery?.Name;
        DeliveryPostalCode = delivery?.PostalCode;
        DeliveryAddress = delivery?.Address;
        DeliveryPhone = delivery?.Phone;
    }

    /// <summary>出荷元の倉庫を設定する（任意）。</summary>
    /// <param name="warehouseId">倉庫の Id（指定しないなら null）。</param>
    public void SetWarehouse(int? warehouseId)
    {
        EnsureModifiable("変更");
        WarehouseId = warehouseId;
    }

    /// <summary>担当者を設定する。担当者が変わらなければ、部署は受注した時点のままにする。</summary>
    /// <param name="employeeId">担当する社員の Id。</param>
    /// <param name="departmentId">担当する部署の Id。</param>
    public void AssignStaff(int? employeeId, int? departmentId)
    {
        EnsureModifiable("変更");
        if (StaffEmployeeId == employeeId && DepartmentId is not null)
        {
            return;
        }

        StaffEmployeeId = employeeId;
        DepartmentId = departmentId;
    }

    /// <summary>受注の税率ごとの消費税（手入力を反映）。</summary>
    /// <returns>税率ごとの金額と消費税。</returns>
    public IReadOnlyList<SalesTaxLine> CalculateTax()
        => SalesTax.Calculate(TaxableLines(), Settings, TaxAdjustments.ToDictionary(a => a.TaxCategory, a => a.TaxAmount));

    /// <summary>税計算の対象の明細（受注の明細の順）。</summary>
    /// <returns>明細ごとの金額・税率・単価の基準。</returns>
    private List<TaxableLine> TaxableLines()
        => Lines.Select(l => new TaxableLine(l.Amount, TaxRateTable.Get(l.TaxCategory, OrderDate), l.IsTaxInclusive)).ToList();

    /// <summary>明細ごとの税抜金額を、今の税の計算（手入力を含む）に合わせて決め直す。</summary>
    private void UpdateNetAmounts()
    {
        var lines = TaxableLines();
        var net = SalesNetAmounts.Allocate(lines, CalculateTax(), TaxRounding);
        for (var i = 0; i < Lines.Count; i++)
        {
            Lines[i].NetAmount = net[i];
        }
    }

    /// <summary>
    /// 手入力の消費税を設定する。指定のない税率は自動計算に戻る。
    /// 計算単位が「伝票」でない場合と、明細にない税率の入力は保存しない。
    /// </summary>
    /// <param name="entered">税区分ごとの手入力した消費税額。</param>
    public void SetTaxAdjustments(IReadOnlyDictionary<TaxCategory, decimal> entered)
    {
        ArgumentNullException.ThrowIfNull(entered);
        EnsureModifiable("変更");

        var results = SalesTax.Calculate(TaxableLines(), Settings, entered);
        var error = results.Select(r => r.Error).FirstOrDefault(e => e is not null);
        if (error is not null)
        {
            throw new DomainException(error);
        }

        var accepted = results.Where(r => r.EnteredTax is not null).ToDictionary(r => r.TaxRate.Category, r => r.EnteredTax!.Value);
        TaxAdjustments.RemoveAll(a => !accepted.ContainsKey(a.TaxCategory));
        foreach (var (category, amount) in accepted)
        {
            var existing = TaxAdjustments.SingleOrDefault(a => a.TaxCategory == category);
            if (existing is null)
            {
                TaxAdjustments.Add(new SalesOrderTaxAdjustment { TaxCategory = category, TaxAmount = amount });
            }
            else
            {
                existing.TaxAmount = amount;
            }
        }

        UpdateNetAmounts();
    }

    /// <summary>受注を取り消す。</summary>
    public void Cancel()
    {
        EnsureModifiable("取消");
        Status = SalesOrderStatus.Cancelled;
    }

    /// <summary>出荷した数量（基準単位）を記録して、受注の状態を進める。受注残を超える出荷はできない。</summary>
    /// <param name="lineNo">受注の行番号。</param>
    /// <param name="quantity">出荷する数量（基準単位）。</param>
    public void RecordShipment(int lineNo, decimal quantity)
    {
        if (Status is SalesOrderStatus.Cancelled or SalesOrderStatus.Shipped or SalesOrderStatus.Lost)
        {
            throw new DomainException("取消、出荷済、失注の受注は出荷できません。");
        }

        var line = Lines.SingleOrDefault(l => l.LineNo == lineNo)
            ?? throw new DomainException($"受注に {lineNo} 行目はありません。");

        if (quantity <= 0)
        {
            throw new DomainException("出荷数量は0より大きい値にしてください。");
        }

        if (quantity > line.RemainingQuantity)
        {
            throw new DomainException($"{lineNo}行目の出荷数量が受注残（{line.RemainingQuantity:#,##0.#####}{line.BaseUnit}）を超えています。");
        }

        line.ShippedQuantity += quantity;
        RecalculateStatus();
    }

    /// <summary>明細の受注残を失注にする。出荷しないので、受注残から消える。</summary>
    /// <param name="lineNo">受注の行番号。</param>
    public void MarkLost(int lineNo)
    {
        var line = FindLine(lineNo);
        if (Status == SalesOrderStatus.Cancelled || line.RemainingQuantity <= 0)
        {
            throw new DomainException($"{lineNo}行目には受注残がありません。");
        }

        line.LostQuantity += line.RemainingQuantity;
        RecalculateStatus();
    }

    /// <summary>失注を取り消して、受注残に戻す。</summary>
    /// <param name="lineNo">受注の行番号。</param>
    public void RestoreLost(int lineNo)
    {
        var line = FindLine(lineNo);
        if (Status == SalesOrderStatus.Cancelled || line.LostQuantity <= 0)
        {
            throw new DomainException($"{lineNo}行目は失注していません。");
        }

        line.LostQuantity = 0;
        RecalculateStatus();
    }

    /// <summary>行番号の明細を返す。</summary>
    /// <param name="lineNo">行番号。</param>
    /// <returns>受注の明細。</returns>
    private SalesOrderLine FindLine(int lineNo)
        => Lines.SingleOrDefault(l => l.LineNo == lineNo)
            ?? throw new DomainException($"受注に {lineNo} 行目はありません。");

    /// <summary>出荷済と失注の数量から状態を決める。</summary>
    private void RecalculateStatus()
    {
        var shipped = Lines.Any(l => l.ShippedQuantity > 0);
        var remaining = Lines.Any(l => l.RemainingQuantity > 0);
        Status = (shipped, remaining) switch
        {
            (true, true) => SalesOrderStatus.PartiallyShipped,
            (true, false) => SalesOrderStatus.Shipped,
            (false, true) => SalesOrderStatus.Ordered,
            _ => SalesOrderStatus.Lost,
        };
    }

    /// <summary>出荷の取消や赤伝で、出荷した数量（基準単位）を受注残に戻す。</summary>
    /// <param name="lineNo">受注の行番号。</param>
    /// <param name="quantity">戻す数量（基準単位）。</param>
    public void CancelShipment(int lineNo, decimal quantity)
    {
        var line = Lines.SingleOrDefault(l => l.LineNo == lineNo)
            ?? throw new DomainException($"受注に {lineNo} 行目はありません。");

        if (quantity <= 0 || quantity > line.ShippedQuantity)
        {
            throw new DomainException($"{lineNo}行目：戻す数量が出荷済の数量と合いません。");
        }

        line.ShippedQuantity -= quantity;
        RecalculateStatus();
    }

    /// <summary>明細の入力内容を確かめる。</summary>
    /// <param name="line">明細の内容。</param>
    /// <param name="lineNo">行番号。</param>
    private static void Validate(SalesOrderLineSpec line, int lineNo)
    {
        if (line.Quantity <= 0)
        {
            throw new DomainException($"{lineNo}行目：数量は0より大きい値にしてください。");
        }

        if (line.UnitPrice < 0)
        {
            throw new DomainException($"{lineNo}行目：単価は0以上にしてください。");
        }

        if (decimal.Round(line.Quantity, 2) != line.Quantity)
        {
            throw new DomainException($"{lineNo}行目：数量は小数第2位までで入力してください。");
        }

        if (line.ConversionQuantity <= 0 || line.ConversionQuantity > ProductUnit.MaxConversion
            || decimal.Round(line.ConversionQuantity, ProductUnit.ConversionDecimalPlaces) != line.ConversionQuantity)
        {
            throw new DomainException($"{lineNo}行目：換算数量は0より大きい、小数第{ProductUnit.ConversionDecimalPlaces}位までの値にしてください。");
        }

        if (decimal.Round(line.UnitPrice, 3) != line.UnitPrice)
        {
            throw new DomainException($"{lineNo}行目：単価は小数第3位までで入力してください。");
        }

        if (line.IsTaxInclusive && !line.TaxCategory.IsTaxable())
        {
            throw new DomainException($"{lineNo}行目：税込単価にできるのは、課税の区分（標準・軽減）だけです。");
        }

        if (line.IsTaxInclusive && line.Behavior == LineBehavior.TaxAdjust)
        {
            throw new DomainException($"{lineNo}行目：消費税調整の行は、税込単価にできません。");
        }
    }

    /// <summary>出荷前の受注でなければエラーにする。</summary>
    /// <param name="operation">エラーメッセージに入れる操作の名前。</param>
    private void EnsureModifiable(string operation)
    {
        if (!CanModify)
        {
            throw new DomainException($"出荷が始まった受注や取り消した受注は{operation}できません。");
        }
    }
}
