using System.ComponentModel.DataAnnotations;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Sales;

/// <summary>出荷・売上伝票の状態。</summary>
public enum SalesSlipStatus
{
    /// <summary>出荷したが、検収されていないので売上は未計上（検収基準）。</summary>
    [Display(Name = "未検収")]
    AwaitingAcceptance = 1,

    [Display(Name = "売上計上")]
    Posted = 2,

    /// <summary>計上後に赤伝で打ち消した。</summary>
    [Display(Name = "赤伝取消")]
    Reversed = 3,

    /// <summary>計上前に出荷を取り消した。</summary>
    [Display(Name = "出荷取消")]
    Cancelled = 9,
}

/// <summary>
/// 出荷・売上伝票。受注を何回かに分けて出荷できる（1回の出荷が1枚）。
/// 売上は、出荷基準なら出荷日、検収基準なら検収日に計上する。
/// </summary>
public class SalesSlip : AuditableEntity
{
    public string SlipNumber { get; private set; } = string.Empty;

    /// <summary>出荷元の受注。直接売上は null。</summary>
    public int? SalesOrderId { get; private set; }

    public int CustomerId { get; private set; }

    /// <summary>請求先（出荷した時点。請求先がなければ得意先自身）。売掛金の相手先。</summary>
    public int BillingCustomerId { get; private set; }

    public DateOnly ShipmentDate { get; private set; }

    /// <summary>売上の計上日。未計上は null。</summary>
    public DateOnly? SalesDate { get; private set; }

    public RevenueRecognitionBasis RecognitionBasis { get; private set; }

    public SalesSlipStatus Status { get; private set; }

    /// <summary>赤伝の場合、打ち消した元の伝票。</summary>
    public int? ReversalOfId { get; private set; }

    public bool IsReversal => ReversalOfId is not null;

    // 受注した時点の設定を引き継ぐ。
    public TaxCalculationUnit TaxUnit { get; private set; }

    public RoundingMode TaxRounding { get; private set; }

    public RoundingMode AmountRounding { get; private set; }

    public TradeSettings Settings => new(TaxUnit, TaxRounding, AmountRounding);

    public int? StaffEmployeeId { get; private set; }

    public int? DepartmentId { get; private set; }

    public string? DeliveryName { get; private set; }

    public string? DeliveryPostalCode { get; private set; }

    public string? DeliveryAddress { get; private set; }

    public string? DeliveryPhone { get; private set; }

    public string? Note { get; private set; }

    public decimal AmountExcludingTax { get; private set; }

    public decimal TaxAmount { get; private set; }

    public decimal AmountIncludingTax => AmountExcludingTax + TaxAmount;

    /// <summary>この伝票を請求した請求書。未請求は null。</summary>
    public Billing.Invoice? Invoice { get; internal set; }

    public int? InvoiceId { get; internal set; }

    /// <summary>売上の仕訳。未計上は null。</summary>
    public JournalEntry? JournalEntry { get; private set; }

    public int? JournalEntryId { get; private set; }

    public List<SalesSlipLine> Lines { get; private set; } = [];

    public List<SalesSlipTax> Taxes { get; private set; } = [];

    /// <summary>
    /// 受注から出荷する。<paramref name="quantities"/> は受注の行番号ごとの出荷数量（0の行は出荷しない）。
    /// 受注の出荷済数量と状態も進める。
    /// </summary>
    public static SalesSlip Ship(
        string number,
        SalesOrder order,
        IReadOnlyDictionary<int, decimal> quantities,
        DateOnly shipmentDate,
        RevenueRecognitionBasis basis,
        int billingCustomerId,
        IReadOnlyDictionary<TaxCategory, decimal>? enteredTax = null,
        string? note = null)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(quantities);

        if (shipmentDate < order.OrderDate)
        {
            throw new DomainException("出荷日は受注日以降の日付にしてください。");
        }

        var shipped = quantities.Where(q => q.Value != 0).OrderBy(q => q.Key).ToList();
        if (shipped.Count == 0)
        {
            throw new DomainException("出荷する数量を1行以上入力してください。");
        }

        var slip = new SalesSlip
        {
            SlipNumber = number,
            SalesOrderId = order.Id,
            CustomerId = order.CustomerId,
            BillingCustomerId = billingCustomerId,
            ShipmentDate = shipmentDate,
            RecognitionBasis = basis,
            Status = SalesSlipStatus.AwaitingAcceptance,
            TaxUnit = order.TaxUnit,
            TaxRounding = order.TaxRounding,
            AmountRounding = order.AmountRounding,
            StaffEmployeeId = order.StaffEmployeeId,
            DepartmentId = order.DepartmentId,
            DeliveryName = order.DeliveryName,
            DeliveryPostalCode = order.DeliveryPostalCode,
            DeliveryAddress = order.DeliveryAddress,
            DeliveryPhone = order.DeliveryPhone,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
        };

        foreach (var (orderLineNo, quantity) in shipped)
        {
            if (decimal.Round(quantity, 2) != quantity)
            {
                throw new DomainException($"受注{orderLineNo}行目：出荷数量は小数第2位までで入力してください。");
            }

            order.RecordShipment(orderLineNo, quantity);
            var source = order.Lines.Single(l => l.LineNo == orderLineNo);
            slip.Lines.Add(new SalesSlipLine
            {
                LineNo = slip.Lines.Count + 1,
                OrderLineNo = orderLineNo,
                ProductId = source.ProductId,
                CategoryName = source.Behavior == LineBehavior.Normal ? "売上" : source.CategoryName,
                Behavior = source.Behavior,
                IsAmountOverridden = source.IsAmountOverridden && quantity == source.Quantity,
                ProductName = source.ProductName,
                Unit = source.Unit,
                Quantity = quantity,
                UnitPrice = source.UnitPrice,
                TaxCategory = source.TaxCategory,
                Amount = ShipmentAmount(source, quantity, slip.AmountRounding),
            });
        }

        // 未計上の間も、納品する金額として税額を持つ。税率は出荷日で決める。
        var taxes = slip.CalculateTax(shipmentDate, enteredTax);
        var error = taxes.Select(t => t.Error).FirstOrDefault(e => e is not null);
        if (error is not null)
        {
            throw new DomainException(error);
        }

        slip.ApplyTax(taxes);
        return slip;
    }

    /// <summary>
    /// 出荷する分の金額。受注の明細を一度で全部出荷する場合は受注の金額（直接変えた金額を含む）、
    /// 分割する場合は出荷数量×単価。
    /// </summary>
    public static decimal ShipmentAmount(SalesOrderLine source, decimal quantity, RoundingMode rounding)
    {
        ArgumentNullException.ThrowIfNull(source);
        return quantity == source.Quantity
            ? source.Amount
            : SalesOrderLine.CalculateAmount(quantity, source.UnitPrice, rounding, source.Behavior);
    }

    /// <summary>受注を通さない直接売上。登録したら <see cref="Post"/> で計上する。</summary>
    public static SalesSlip Direct(
        string number,
        int customerId,
        int billingCustomerId,
        DateOnly salesDate,
        TradeSettings settings,
        IReadOnlyList<SalesOrderLineSpec> lines,
        int? staffEmployeeId = null,
        int? departmentId = null,
        IReadOnlyDictionary<TaxCategory, decimal>? enteredTax = null,
        string? note = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(lines);
        if (lines.Count is 0 or > SalesOrder.MaxLines)
        {
            throw new DomainException($"明細は1〜{SalesOrder.MaxLines}行で入力してください。");
        }

        var slip = new SalesSlip
        {
            SlipNumber = number,
            CustomerId = customerId,
            BillingCustomerId = billingCustomerId,
            ShipmentDate = salesDate,
            RecognitionBasis = RevenueRecognitionBasis.Shipment,
            Status = SalesSlipStatus.AwaitingAcceptance,
            TaxUnit = settings.TaxUnit,
            TaxRounding = settings.TaxRounding,
            AmountRounding = settings.AmountRounding,
            StaffEmployeeId = staffEmployeeId,
            DepartmentId = departmentId,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
        };

        foreach (var (line, index) in lines.Select((l, i) => (l, i)))
        {
            if (line.Quantity <= 0 || line.UnitPrice < 0)
            {
                throw new DomainException($"{index + 1}行目：数量は0より大きく、単価は0以上にしてください。");
            }

            var amount = SalesOrderLine.AmountOf(line.Quantity, line.UnitPrice, slip.AmountRounding, line.Behavior, line.Amount);
            slip.Lines.Add(new SalesSlipLine
            {
                LineNo = index + 1,
                ProductId = line.ProductId,
                ProductName = line.ProductName,
                Unit = line.Unit,
                CategoryName = line.CategoryName,
                Behavior = line.Behavior,
                Quantity = line.Quantity,
                UnitPrice = line.UnitPrice,
                TaxCategory = line.TaxCategory,
                Amount = amount,
                IsAmountOverridden = amount != SalesOrderLine.CalculateAmount(line.Quantity, line.UnitPrice, slip.AmountRounding, line.Behavior),
            });
        }

        var taxes = slip.CalculateTax(salesDate, enteredTax);
        var error = taxes.Select(t => t.Error).FirstOrDefault(e => e is not null);
        if (error is not null)
        {
            throw new DomainException(error);
        }

        slip.ApplyTax(taxes);
        return slip;
    }

    /// <summary>指定した日の税率で、この伝票の消費税を計算する。</summary>
    public IReadOnlyList<SalesTaxLine> CalculateTax(DateOnly date, IReadOnlyDictionary<TaxCategory, decimal>? enteredTax)
        => SalesTax.Calculate(
            Lines.Select(l => new TaxableLine(l.Amount, TaxRateTable.Get(l.TaxCategory, date))), Settings, enteredTax);

    /// <summary>
    /// 売上を計上する。仕訳は <paramref name="createJournal"/> で金額が確定してから作る。
    /// 税率は計上日で決め、出荷時に手入力した消費税が範囲外になった場合は自動計算にする。
    /// </summary>
    public void Post(DateOnly salesDate, Func<SalesSlip, JournalEntry> createJournal)
    {
        ArgumentNullException.ThrowIfNull(createJournal);
        if (Status != SalesSlipStatus.AwaitingAcceptance)
        {
            throw new DomainException("この伝票はすでに計上または取り消されています。");
        }

        if (salesDate < ShipmentDate)
        {
            throw new DomainException("検収日は出荷日以降の日付にしてください。");
        }

        var entered = Taxes.Where(t => t.IsAdjusted).ToDictionary(t => t.TaxCategory, t => t.TaxAmount);
        ApplyTax(CalculateTax(salesDate, entered));
        SalesDate = salesDate;
        Status = SalesSlipStatus.Posted;
        // サンプルだけの伝票など、金額が動かない場合は仕訳を作らない。
        if (AmountExcludingTax != 0 || TaxAmount != 0)
        {
            JournalEntry = createJournal(this);
        }
    }

    /// <summary>
    /// 計上した売上を赤伝で取り消す。この伝票は変更せずに状態だけを変え、金額をマイナスにした赤伝と赤仕訳を返す。
    /// 出荷した数量は受注残に戻す。
    /// </summary>
    public SalesSlip Reverse(string number, DateOnly date, SalesOrder? order, Func<JournalEntry, JournalEntry> reverseJournal)
    {
        ArgumentNullException.ThrowIfNull(reverseJournal);
        if (Status != SalesSlipStatus.Posted || IsReversal)
        {
            throw new DomainException("赤伝で取り消せるのは、計上済みの伝票だけです。");
        }

        if (date < SalesDate)
        {
            throw new DomainException("赤伝の日付は、元の伝票の計上日以降にしてください。");
        }

        if (JournalEntry is null && (AmountExcludingTax != 0 || TaxAmount != 0))
        {
            throw new InvalidOperationException("仕訳を読み込んでから取り消してください。");
        }

        ReturnToOrder(order);
        Status = SalesSlipStatus.Reversed;

        return new SalesSlip
        {
            SlipNumber = number,
            SalesOrderId = SalesOrderId,
            CustomerId = CustomerId,
            BillingCustomerId = BillingCustomerId,
            ShipmentDate = date,
            SalesDate = date,
            RecognitionBasis = RecognitionBasis,
            Status = SalesSlipStatus.Posted,
            ReversalOfId = Id,
            TaxUnit = TaxUnit,
            TaxRounding = TaxRounding,
            AmountRounding = AmountRounding,
            StaffEmployeeId = StaffEmployeeId,
            DepartmentId = DepartmentId,
            DeliveryName = DeliveryName,
            DeliveryPostalCode = DeliveryPostalCode,
            DeliveryAddress = DeliveryAddress,
            DeliveryPhone = DeliveryPhone,
            Note = $"{SlipNumber} の赤伝",
            AmountExcludingTax = -AmountExcludingTax,
            TaxAmount = -TaxAmount,
            Lines = Lines.Select(l => new SalesSlipLine
            {
                LineNo = l.LineNo, OrderLineNo = l.OrderLineNo, ProductId = l.ProductId, ProductName = l.ProductName,
                Unit = l.Unit, CategoryName = l.CategoryName, Behavior = l.Behavior, IsAmountOverridden = l.IsAmountOverridden,
                Quantity = -l.Quantity, UnitPrice = l.UnitPrice, TaxCategory = l.TaxCategory, Amount = -l.Amount,
            }).ToList(),
            Taxes = Taxes.Select(t => new SalesSlipTax
            {
                TaxCategory = t.TaxCategory, TaxRate = t.TaxRate, AmountExcludingTax = -t.AmountExcludingTax,
                TaxAmount = -t.TaxAmount, IsAdjusted = t.IsAdjusted,
            }).ToList(),
            JournalEntry = JournalEntry is null ? null : reverseJournal(JournalEntry),
        };
    }

    /// <summary>計上前（未検収）の出荷を取り消す。仕訳はないので赤伝は作らない。</summary>
    public void CancelShipment(SalesOrder? order)
    {
        if (Status != SalesSlipStatus.AwaitingAcceptance)
        {
            throw new DomainException("出荷の取消ができるのは、未検収の伝票だけです。");
        }

        ReturnToOrder(order);
        Status = SalesSlipStatus.Cancelled;
    }

    private void ReturnToOrder(SalesOrder? order)
    {
        if (SalesOrderId is null)
        {
            return;
        }

        ArgumentNullException.ThrowIfNull(order);
        foreach (var line in Lines)
        {
            order.CancelShipment(line.OrderLineNo, line.Quantity);
        }
    }

    private void ApplyTax(IReadOnlyList<SalesTaxLine> taxes)
    {
        foreach (var tax in taxes)
        {
            var row = Taxes.SingleOrDefault(t => t.TaxCategory == tax.TaxRate.Category);
            if (row is null)
            {
                row = new SalesSlipTax { TaxCategory = tax.TaxRate.Category };
                Taxes.Add(row);
            }

            row.TaxRate = tax.TaxRate.Rate;
            row.AmountExcludingTax = tax.AmountExcludingTax;
            row.TaxAmount = tax.TaxAmount;
            row.IsAdjusted = tax.EnteredTax is not null && tax.Error is null;
        }

        AmountExcludingTax = Taxes.Sum(t => t.AmountExcludingTax);
        TaxAmount = Taxes.Sum(t => t.TaxAmount);
    }
}
