using System.ComponentModel.DataAnnotations;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Sales;

/// <summary>受注の状態。</summary>
public enum SalesOrderStatus
{
    [Display(Name = "受注")]
    Ordered = 1,

    [Display(Name = "一部出荷")]
    PartiallyShipped = 2,

    [Display(Name = "出荷済")]
    Shipped = 3,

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
public sealed record SalesOrderLineSpec(
    int? ProductId, string ProductName, string Unit, decimal Quantity, decimal UnitPrice, TaxCategory TaxCategory,
    LineBehavior Behavior = LineBehavior.Normal, string CategoryName = "受注", decimal? Amount = null,
    string? RelatedSlipNumber = null, decimal ConversionQuantity = 1, string? BaseUnit = null);

/// <summary>
/// 受注。受注は簿記上の取引ではない（資産・負債が動かない）ので、仕訳は作らない。
/// 仕訳は出荷して売上を計上するときに作る。
/// </summary>
public class SalesOrder : AuditableEntity
{
    public const int MaxLines = 50;

    public string OrderNumber { get; set; } = string.Empty;

    public int CustomerId { get; private set; }

    public DateOnly OrderDate { get; private set; }

    public DateOnly? RequestedDeliveryDate { get; private set; }

    public string? Note { get; private set; }

    /// <summary>担当者（社員）。担当者印入りの帳票ではこの人の印を使う。</summary>
    public int? StaffEmployeeId { get; private set; }

    /// <summary>担当者の部署。後で異動しても伝票の部署が変わらないように保存する。</summary>
    public int? DepartmentId { get; private set; }

    /// <summary>納入先マスタの Id。直送先や、得意先に納める場合は null。</summary>
    public int? DeliveryDestinationId { get; private set; }

    /// <summary>納入先名。null は得意先に納める。</summary>
    public string? DeliveryName { get; private set; }

    public string? DeliveryPostalCode { get; private set; }

    public string? DeliveryAddress { get; private set; }

    public string? DeliveryPhone { get; private set; }

    /// <summary>受注した時点の消費税の計算単位。マスタを後で変えても受注の金額が変わらないように保存する。</summary>
    public TaxCalculationUnit TaxUnit { get; private set; } = TradeSettings.Default.TaxUnit;

    /// <summary>受注した時点の消費税の端数処理。</summary>
    public RoundingMode TaxRounding { get; private set; } = TradeSettings.Default.TaxRounding;

    /// <summary>受注した時点の金額の端数処理。</summary>
    public RoundingMode AmountRounding { get; private set; } = TradeSettings.Default.AmountRounding;

    /// <summary>この受注の計算に使う設定。</summary>
    public TradeSettings Settings => new(TaxUnit, TaxRounding, AmountRounding);

    public SalesOrderStatus Status { get; private set; } = SalesOrderStatus.Ordered;

    public List<SalesOrderLine> Lines { get; private set; } = [];

    public List<SalesOrderTaxAdjustment> TaxAdjustments { get; private set; } = [];

    /// <summary>税抜の合計。消費税は設定に従って計算するため、ここには持たない。</summary>
    public decimal AmountExcludingTax => Lines.Sum(l => l.Amount);

    /// <summary>出荷が始まる前だけ、内容の変更と取消ができる。</summary>
    public bool CanModify => Status == SalesOrderStatus.Ordered && Lines.All(l => l.LostQuantity == 0);

    /// <summary>
    /// 受注内容を設定する（新規登録と変更で共通）。
    /// <paramref name="settings"/> を省略すると、保存している設定のまま計算する。
    /// </summary>
    public void SetContents(
        int customerId,
        DateOnly orderDate,
        DateOnly? requestedDeliveryDate,
        string? note,
        IReadOnlyList<SalesOrderLineSpec> lines,
        TradeSettings? settings = null)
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
    }

    /// <summary>納入先を設定する。null なら得意先に納める。</summary>
    public void SetDelivery(DeliveryInfo? delivery)
    {
        EnsureModifiable("変更");
        DeliveryDestinationId = delivery?.DestinationId;
        DeliveryName = delivery?.Name;
        DeliveryPostalCode = delivery?.PostalCode;
        DeliveryAddress = delivery?.Address;
        DeliveryPhone = delivery?.Phone;
    }

    /// <summary>担当者を設定する。担当者が変わらなければ、部署は受注した時点のままにする。</summary>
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
    public IReadOnlyList<SalesTaxLine> CalculateTax()
        => SalesTax.Calculate(
            Lines.Select(l => new TaxableLine(l.Amount, TaxRateTable.Get(l.TaxCategory, OrderDate))),
            Settings,
            TaxAdjustments.ToDictionary(a => a.TaxCategory, a => a.TaxAmount));

    /// <summary>
    /// 手入力の消費税を設定する。指定のない税率は自動計算に戻る。
    /// 計算単位が「伝票」でない場合と、明細にない税率の入力は保存しない。
    /// </summary>
    public void SetTaxAdjustments(IReadOnlyDictionary<TaxCategory, decimal> entered)
    {
        ArgumentNullException.ThrowIfNull(entered);
        EnsureModifiable("変更");

        var results = SalesTax.Calculate(
            Lines.Select(l => new TaxableLine(l.Amount, TaxRateTable.Get(l.TaxCategory, OrderDate))), Settings, entered);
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
    }

    public void Cancel()
    {
        EnsureModifiable("取消");
        Status = SalesOrderStatus.Cancelled;
    }

    /// <summary>出荷した数量（基準単位）を記録して、受注の状態を進める。受注残を超える出荷はできない。</summary>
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
    }

    private void EnsureModifiable(string operation)
    {
        if (!CanModify)
        {
            throw new DomainException($"出荷が始まった受注や取り消した受注は{operation}できません。");
        }
    }
}
