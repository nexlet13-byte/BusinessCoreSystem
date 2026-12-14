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

    /// <summary>売上を計上した。</summary>
    [Display(Name = "売上計上")]
    Posted = 2,

    /// <summary>計上後に赤伝で打ち消した。</summary>
    [Display(Name = "赤伝取消")]
    Reversed = 3,

    /// <summary>計上前に出荷を取り消した。</summary>
    [Display(Name = "出荷取消")]
    Cancelled = 9,
}

/// <summary>訂正後の明細（元の伝票の行番号ごと）。数量0は行の削除。調整の行は <paramref name="Amount"/> だけを使う。</summary>
/// <param name="LineNo">元の伝票の行番号。</param>
/// <param name="Quantity">訂正後の数量（0は行の削除）。</param>
/// <param name="UnitPrice">訂正後の単価。</param>
/// <param name="Amount">直接指定する金額（指定しない場合は null）。</param>
public sealed record SlipLineCorrection(int LineNo, decimal Quantity, decimal UnitPrice, decimal? Amount = null);

/// <summary>
/// 出荷・売上伝票。受注を何回かに分けて出荷できる（1回の出荷が1枚）。
/// 売上は、出荷基準なら出荷日、検収基準なら検収日に計上する。
/// </summary>
public class SalesSlip : AuditableEntity
{
    /// <summary>伝票番号。</summary>
    public string SlipNumber { get; private set; } = string.Empty;

    /// <summary>出荷元の受注。直接売上は null。</summary>
    public int? SalesOrderId { get; private set; }

    /// <summary>得意先の Id。</summary>
    public int CustomerId { get; private set; }

    /// <summary>請求先（出荷した時点。請求先がなければ得意先自身）。売掛金の相手先。</summary>
    public int BillingCustomerId { get; private set; }

    /// <summary>出荷日。</summary>
    public DateOnly ShipmentDate { get; private set; }

    /// <summary>起票日（伝票を起こした日）。</summary>
    public DateOnly IssueDate { get; private set; }

    /// <summary>納品日。</summary>
    public DateOnly DeliveryDate { get; private set; }

    /// <summary>請求日。締日以前の請求日の伝票が、その締めの対象になる。未計上で指定がなければ null。</summary>
    public DateOnly? BillingDate { get; private set; }

    /// <summary>計上基準で決まる売上の日付（検収基準は検収の登録で決まるので、出荷日を使う）。</summary>
    public DateOnly PlannedSalesDate => RecognitionBasis switch
    {
        RevenueRecognitionBasis.SalesDate => IssueDate,
        RevenueRecognitionBasis.Delivery => DeliveryDate,
        _ => ShipmentDate,
    };

    /// <summary>請求日を変えられるか（計上済みで未請求の、赤伝でも赤伝で取り消した元の伝票でもないもの）。</summary>
    public bool CanChangeBillingDate
        => Status == SalesSlipStatus.Posted && !IsReversal && SalesDate is not null && InvoiceId is null && Invoice is null;

    /// <summary>未請求の伝票の請求日を変える（次の締めに回すなど）。</summary>
    /// <param name="date">新しい請求日。</param>
    public void ChangeBillingDate(DateOnly date)
    {
        if (InvoiceId is not null || Invoice is not null)
        {
            throw new DomainException("請求済みの伝票の請求日は変えられません。先に締めを取り消してください。");
        }

        if (IsReversal || Status == SalesSlipStatus.Reversed)
        {
            // 赤伝と、赤伝で打ち消した元の伝票は、同じ締めで請求する（赤伝だけが先に締められないようにする）。
            throw new DomainException("赤伝と、赤伝で取り消した伝票の請求日は変えられません。");
        }

        if (Status != SalesSlipStatus.Posted || SalesDate is not { } salesDate)
        {
            throw new DomainException("請求日を変えられるのは、計上済みの伝票だけです。");
        }

        if (date < salesDate)
        {
            throw new DomainException("請求日は計上日以降にしてください。");
        }

        BillingDate = date;
    }

    /// <summary>売上の計上日。未計上は null。</summary>
    public DateOnly? SalesDate { get; private set; }

    /// <summary>売上の計上基準。</summary>
    public RevenueRecognitionBasis RecognitionBasis { get; private set; }

    /// <summary>伝票の状態。</summary>
    public SalesSlipStatus Status { get; private set; }

    /// <summary>赤伝の場合、打ち消した元の伝票。</summary>
    public int? ReversalOfId { get; private set; }

    /// <summary>赤伝かどうか。</summary>
    public bool IsReversal => ReversalOfId is not null;

    /// <summary>訂正後の伝票の場合、訂正した元の伝票。</summary>
    public int? CorrectionOfId { get; private set; }

    // 受注した時点の設定を引き継ぐ。
    /// <summary>消費税の端数処理をする単位。</summary>
    public TaxCalculationUnit TaxUnit { get; private set; }

    /// <summary>消費税の端数処理。</summary>
    public RoundingMode TaxRounding { get; private set; }

    /// <summary>金額の端数処理。</summary>
    public RoundingMode AmountRounding { get; private set; }

    /// <summary>この伝票の計算に使う設定。</summary>
    public TradeSettings Settings => new(TaxUnit, TaxRounding, AmountRounding);

    /// <summary>担当者（社員）の Id。</summary>
    public int? StaffEmployeeId { get; private set; }

    /// <summary>担当者の部署の Id。</summary>
    public int? DepartmentId { get; private set; }

    /// <summary>納入先名（null は得意先に納める）。</summary>
    public string? DeliveryName { get; private set; }

    /// <summary>納入先の郵便番号。</summary>
    public string? DeliveryPostalCode { get; private set; }

    /// <summary>納入先の住所。</summary>
    public string? DeliveryAddress { get; private set; }

    /// <summary>納入先の電話番号。</summary>
    public string? DeliveryPhone { get; private set; }

    /// <summary>備考。</summary>
    public string? Note { get; private set; }

    /// <summary>出荷した時点の、納品書に印字するマスタの内容（JSON）。</summary>
    public string? PrintSnapshot { get; private set; }

    /// <summary>納品書に印字するマスタの内容を残す。</summary>
    /// <param name="snapshot">印字する内容（JSON）。</param>
    public void RecordPrintSnapshot(string? snapshot) => PrintSnapshot = snapshot;

    /// <summary>税抜の合計金額。</summary>
    public decimal AmountExcludingTax { get; private set; }

    /// <summary>消費税額の合計。</summary>
    public decimal TaxAmount { get; private set; }

    /// <summary>税込の合計金額。</summary>
    public decimal AmountIncludingTax => AmountExcludingTax + TaxAmount;

    /// <summary>この伝票を請求した請求書。未請求は null。</summary>
    public Billing.Invoice? Invoice { get; internal set; }

    /// <summary>請求した請求書の Id。</summary>
    public int? InvoiceId { get; internal set; }

    /// <summary>売上の仕訳。未計上は null。</summary>
    public JournalEntry? JournalEntry { get; private set; }

    /// <summary>売上の仕訳の Id。</summary>
    public int? JournalEntryId { get; private set; }

    /// <summary>伝票の明細。</summary>
    public List<SalesSlipLine> Lines { get; private set; } = [];

    /// <summary>税率ごとの金額と消費税。</summary>
    public List<SalesSlipTax> Taxes { get; private set; } = [];

    /// <summary>
    /// 受注から出荷する。<paramref name="quantities"/> は受注の行番号ごとの出荷数量（0の行は出荷しない）。
    /// 受注の出荷済数量と状態も進める。
    /// </summary>
    /// <param name="number">伝票番号。</param>
    /// <param name="order">出荷する受注。</param>
    /// <param name="quantities">受注の行番号ごとの出荷数量。</param>
    /// <param name="shipmentDate">出荷日。</param>
    /// <param name="basis">売上の計上基準。</param>
    /// <param name="billingCustomerId">請求先の得意先の Id。</param>
    /// <param name="enteredTax">手入力した消費税額。</param>
    /// <param name="note">備考。</param>
    /// <param name="issueDate">起票日（省略すると出荷日）。</param>
    /// <param name="deliveryDate">納品日（省略すると出荷日）。</param>
    /// <param name="billingDate">請求日の指定。</param>
    /// <param name="units">受注と違う単位で出荷する行の単位。</param>
    /// <returns>作成した伝票。</returns>
    public static SalesSlip Ship(
        string number,
        SalesOrder order,
        IReadOnlyDictionary<int, decimal> quantities,
        DateOnly shipmentDate,
        RevenueRecognitionBasis basis,
        int billingCustomerId,
        IReadOnlyDictionary<TaxCategory, decimal>? enteredTax = null,
        string? note = null,
        DateOnly? issueDate = null,
        DateOnly? deliveryDate = null,
        DateOnly? billingDate = null,
        IReadOnlyDictionary<int, ShipmentUnit>? units = null)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(quantities);

        if (shipmentDate < order.OrderDate)
        {
            throw new DomainException("出荷日は受注日以降の日付にしてください。");
        }

        if (deliveryDate < shipmentDate)
        {
            throw new DomainException("納品日は出荷日以降の日付にしてください。");
        }

        if (issueDate < order.OrderDate)
        {
            throw new DomainException("起票日は受注日以降の日付にしてください。");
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
            IssueDate = issueDate ?? shipmentDate,
            DeliveryDate = deliveryDate ?? shipmentDate,
            BillingDate = billingDate,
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
            var source = order.Lines.SingleOrDefault(l => l.LineNo == orderLineNo)
                ?? throw new DomainException($"受注に {orderLineNo} 行目はありません。");
            // 受注と違う単位で出荷する場合は、その単位・換算数量・単価を使う。
            var unit = units?.GetValueOrDefault(orderLineNo);
            var sameUnit = unit is null
                || (unit.Unit == source.Unit && unit.ConversionQuantity == source.ConversionQuantity && unit.UnitPrice == source.UnitPrice);
            var conversion = unit?.ConversionQuantity ?? source.ConversionQuantity;
            var baseQuantity = quantity * conversion;

            // 小数第3位以下の端数（第5位まで）は、受注残のすべてを出荷するときだけ許す（端数の残りが出荷できなくなるのを防ぐ）。
            if (decimal.Round(quantity, 2) != quantity
                && (baseQuantity != source.RemainingQuantity || decimal.Round(quantity, 5) != quantity))
            {
                throw new DomainException($"受注{orderLineNo}行目：出荷数量は小数第2位までで入力してください。");
            }

            order.RecordShipment(orderLineNo, baseQuantity);
            var unitPrice = unit?.UnitPrice ?? source.UnitPrice;
            var amount = ShipmentAmount(source, quantity, unit, slip.AmountRounding);
            slip.Lines.Add(new SalesSlipLine
            {
                LineNo = slip.Lines.Count + 1,
                OrderLineNo = orderLineNo,
                ProductId = source.ProductId,
                CategoryName = source.Behavior == LineBehavior.Normal ? "売上" : source.CategoryName,
                Behavior = source.Behavior,
                // 数量×単価と合わない金額（直した金額、違う単位で出荷したときの端数）は、訂正しても保つ。
                IsAmountOverridden = amount != SalesOrderLine.CalculateAmount(quantity, unitPrice, slip.AmountRounding, source.Behavior),
                ProductName = source.ProductName,
                Unit = unit?.Unit ?? source.Unit,
                BaseUnit = source.BaseUnit,
                ConversionQuantity = conversion,
                Quantity = quantity,
                UnitPrice = unitPrice,
                TaxCategory = source.TaxCategory,
                Amount = amount,
            });
        }

        // 未計上の間も、納品する金額として税額を持つ。税率は計上する日付で決める。
        var taxes = slip.CalculateTax(slip.PlannedSalesDate, enteredTax);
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
    /// <param name="source">受注の明細。</param>
    /// <param name="quantity">出荷する数量。</param>
    /// <param name="rounding">金額の端数処理方法。</param>
    /// <returns>出荷する分の金額。</returns>
    public static decimal ShipmentAmount(SalesOrderLine source, decimal quantity, RoundingMode rounding)
        => ShipmentAmount(source, quantity, unit: null, rounding);

    /// <summary>
    /// 受注と違う単位で出荷する場合は <paramref name="unit"/> を指定する。
    /// 受注の明細を一度で全部出荷するなら、単位が違っても受注の金額（直接変えた金額を含む）。
    /// 違う単位で分割するなら、基準単位あたりの単価に基づいて、最後に1回だけ端数処理する（単価の丸めで金額が減らない）。
    /// </summary>
    /// <param name="source">受注の明細。</param>
    /// <param name="quantity">出荷する数量。</param>
    /// <param name="unit">受注と違う単位（同じ単位なら null）。</param>
    /// <param name="rounding">金額の端数処理方法。</param>
    /// <returns>出荷する分の金額。</returns>
    public static decimal ShipmentAmount(SalesOrderLine source, decimal quantity, ShipmentUnit? unit, RoundingMode rounding)
    {
        ArgumentNullException.ThrowIfNull(source);
        var conversion = unit?.ConversionQuantity ?? source.ConversionQuantity;
        var baseQuantity = quantity * conversion;
        if (baseQuantity == source.BaseQuantity)
        {
            return source.Amount;
        }

        var sameUnit = unit is null
            || (unit.Unit == source.Unit && unit.ConversionQuantity == source.ConversionQuantity && unit.UnitPrice == source.UnitPrice);
        return sameUnit
            ? SalesOrderLine.CalculateAmount(quantity, source.UnitPrice, rounding, source.Behavior)
            : source.AmountOfBaseQuantity(baseQuantity, rounding);
    }

    /// <summary>受注を通さない直接売上。登録したら <see cref="Post"/> で計上する。</summary>
    /// <param name="number">伝票番号。</param>
    /// <param name="customerId">得意先の Id。</param>
    /// <param name="billingCustomerId">請求先の得意先の Id。</param>
    /// <param name="salesDate">売上日。</param>
    /// <param name="settings">税と端数処理の設定。</param>
    /// <param name="lines">明細の内容。</param>
    /// <param name="staffEmployeeId">担当する社員の Id。</param>
    /// <param name="departmentId">担当する部署の Id。</param>
    /// <param name="enteredTax">手入力した消費税額。</param>
    /// <param name="note">備考。</param>
    /// <param name="billingDate">請求日の指定。</param>
    /// <returns>作成した伝票。</returns>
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
        string? note = null,
        DateOnly? billingDate = null)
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
            IssueDate = salesDate,
            DeliveryDate = salesDate,
            BillingDate = billingDate,
            RecognitionBasis = RevenueRecognitionBasis.SalesDate,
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
            // 数量は、商品の行だけでなく、値引き・割戻しの行も小数第2位まで（受注と同じ）。
            if (decimal.Round(line.Quantity, 2) != line.Quantity
                || (line.Behavior.UsesProduct()
                    && (line.ConversionQuantity <= 0
                        || line.ConversionQuantity > ProductUnit.MaxConversion
                        || decimal.Round(line.ConversionQuantity, ProductUnit.ConversionDecimalPlaces) != line.ConversionQuantity)))
            {
                throw new DomainException($"{index + 1}行目：数量は小数第2位まで、換算数量は0より大きく小数第{ProductUnit.ConversionDecimalPlaces}位までで入力してください。");
            }

            var added = new SalesSlipLine
            {
                LineNo = index + 1,
                ProductId = line.ProductId,
                ProductName = line.ProductName,
                Unit = line.Unit,
                BaseUnit = line.BaseUnit ?? line.Unit,
                ConversionQuantity = line.ConversionQuantity,
                CategoryName = line.CategoryName,
                Behavior = line.Behavior,
                TaxCategory = line.TaxCategory,
                RelatedSlipNumber = line.Behavior.IsAdjustment() ? line.RelatedSlipNumber : null,
            };
            slip.SetValues(added, line.Quantity, line.UnitPrice, line.Amount);
            slip.Lines.Add(added);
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

    /// <summary>明細の数量・単価・金額を決める。調整の行は、指定した金額（±）だけを使う。</summary>
    /// <param name="line">値を設定する明細。</param>
    /// <param name="quantity">数量。</param>
    /// <param name="unitPrice">単価。</param>
    /// <param name="amount">直接指定する金額。</param>
    private void SetValues(SalesSlipLine line, decimal quantity, decimal unitPrice, decimal? amount)
    {
        var no = line.LineNo;
        if (line.Behavior.IsAdjustment())
        {
            if (amount is not { } value || value == 0 || value != decimal.Truncate(value))
            {
                throw new DomainException($"{no}行目：調整する額を円単位で入力してください（マイナスも指定できます）。");
            }

            var taxOnly = line.Behavior == LineBehavior.TaxAdjust;
            if (taxOnly && line.TaxCategory == TaxCategory.Exempt)
            {
                throw new DomainException($"{no}行目：消費税調整は、課税の税区分を選んでください。");
            }

            line.Quantity = 1;
            line.UnitPrice = 0;
            line.Amount = taxOnly ? 0 : value;
            line.TaxDelta = taxOnly ? value : 0;
            line.IsAmountOverridden = false;
            return;
        }

        if (quantity <= 0 || unitPrice < 0 || amount < 0)
        {
            throw new DomainException($"{no}行目：数量は0より大きく、単価と金額は0以上にしてください。");
        }

        // 保存できる桁（数量は小数第5位、単価は小数第3位、金額は円単位）を超える値は、黙って丸められるので受け付けない。
        if (decimal.Round(quantity, 5) != quantity || decimal.Round(unitPrice, 3) != unitPrice
            || (amount is { } entered && entered != decimal.Truncate(entered)))
        {
            throw new DomainException($"{no}行目：数量は小数第5位まで、単価は小数第3位まで、金額は円単位で入力してください。");
        }

        line.Quantity = quantity;
        line.UnitPrice = unitPrice;
        line.Amount = SalesOrderLine.AmountOf(quantity, unitPrice, AmountRounding, line.Behavior, amount);
        line.TaxDelta = 0;
        line.IsAmountOverridden = line.Amount != SalesOrderLine.CalculateAmount(quantity, unitPrice, AmountRounding, line.Behavior);
    }

    /// <summary>指定した日の税率で、この伝票の消費税を計算する。</summary>
    /// <param name="date">税率を決める日付。</param>
    /// <param name="enteredTax">手入力した消費税額。</param>
    /// <returns>税率ごとの金額と消費税。</returns>
    public IReadOnlyList<SalesTaxLine> CalculateTax(DateOnly date, IReadOnlyDictionary<TaxCategory, decimal>? enteredTax)
        => SalesTax.Calculate(
            Lines.Select(l => new TaxableLine(l.Amount, TaxRateTable.Get(l.TaxCategory, date))), Settings, enteredTax,
            Lines.GroupBy(l => l.TaxCategory).ToDictionary(g => g.Key, g => g.Sum(l => l.TaxDelta)));

    /// <summary>手入力した消費税（消費税調整の額を除く）。</summary>
    /// <returns>税区分ごとの手入力した消費税額。</returns>
    private Dictionary<TaxCategory, decimal> EnteredTaxes()
        => Taxes.Where(t => t.IsAdjusted).ToDictionary(t => t.TaxCategory, t => t.TaxAmount - t.AdjustmentAmount);

    /// <summary>
    /// 売上を計上する。仕訳は <paramref name="createJournal"/> で金額が確定してから作る。
    /// 税率は計上日で決め、出荷時に手入力した消費税が範囲外になった場合は自動計算にする。
    /// </summary>
    /// <param name="salesDate">計上日。</param>
    /// <param name="createJournal">仕訳を作る処理。</param>
    public void Post(DateOnly salesDate, Func<SalesSlip, JournalEntry> createJournal)
    {
        ArgumentNullException.ThrowIfNull(createJournal);
        if (Status != SalesSlipStatus.AwaitingAcceptance || InvoiceId is not null || Invoice is not null)
        {
            throw new DomainException("この伝票はすでに計上または取り消されています。");
        }

        // 検収は出荷の後。ほかの基準は、基準で決まる日付の売上にする。
        if (RecognitionBasis == RevenueRecognitionBasis.Acceptance && salesDate < ShipmentDate)
        {
            throw new DomainException("検収日は出荷日以降の日付にしてください。");
        }

        if (RecognitionBasis != RevenueRecognitionBasis.Acceptance && salesDate != PlannedSalesDate)
        {
            throw new DomainException($"計上日は {PlannedSalesDate:yyyy/MM/dd} です。");
        }

        ApplyTax(CalculateTax(salesDate, EnteredTaxes()));
        SalesDate = salesDate;
        // 請求日の指定がない場合や、計上日より前の指定（検収が後になった場合など）は、計上日にする。
        BillingDate = BillingDate is { } billing && billing > salesDate ? billing : salesDate;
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
    /// <param name="number">赤伝の番号。</param>
    /// <param name="date">赤伝の日付。</param>
    /// <param name="order">出荷元の受注（直接売上は null）。</param>
    /// <param name="reverseJournal">赤仕訳を作る処理。</param>
    /// <returns>作成した赤伝。</returns>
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
        // 元の伝票が未請求で請求日が先の場合は、赤伝も同じ請求日にして、同じ締めで打ち消す。
        var billingDate = InvoiceId is null && Invoice is null && BillingDate > date ? BillingDate : date;

        return new SalesSlip
        {
            SlipNumber = number,
            SalesOrderId = SalesOrderId,
            CustomerId = CustomerId,
            BillingCustomerId = BillingCustomerId,
            ShipmentDate = date,
            IssueDate = date,
            DeliveryDate = date,
            BillingDate = billingDate,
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
                Unit = l.Unit, BaseUnit = l.BaseUnit, ConversionQuantity = l.ConversionQuantity, CategoryName = l.CategoryName, Behavior = l.Behavior, IsAmountOverridden = l.IsAmountOverridden,
                Quantity = -l.Quantity, UnitPrice = l.UnitPrice, TaxCategory = l.TaxCategory, Amount = -l.Amount,
                TaxDelta = -l.TaxDelta, RelatedSlipNumber = l.RelatedSlipNumber,
            }).ToList(),
            Taxes = Taxes.Select(t => new SalesSlipTax
            {
                TaxCategory = t.TaxCategory, TaxRate = t.TaxRate, AmountExcludingTax = -t.AmountExcludingTax,
                TaxAmount = -t.TaxAmount, IsAdjusted = t.IsAdjusted, AdjustmentAmount = -t.AdjustmentAmount,
            }).ToList(),
            JournalEntry = JournalEntry is null ? null : reverseJournal(JournalEntry),
        };
    }

    /// <summary>訂正できる伝票（計上済みで、請求前）。</summary>
    public bool CanCorrect => Status == SalesSlipStatus.Posted && !IsReversal && InvoiceId is null && Invoice is null;

    /// <summary>
    /// 請求前の伝票を訂正する。元の伝票を打ち消す赤伝と、訂正後の黒伝を、元の計上日で作る。
    /// 変えられるのは数量・単価・金額だけで、数量を0にした行は削除する。請求後の訂正は調整の区分を使う。
    /// </summary>
    /// <param name="redNumber">赤伝の番号。</param>
    /// <param name="correctedNumber">訂正後の伝票の番号。</param>
    /// <param name="corrections">行ごとの訂正内容。</param>
    /// <param name="order">出荷元の受注（直接売上は null）。</param>
    /// <param name="reverseJournal">赤仕訳を作る処理。</param>
    /// <param name="createJournal">訂正後の売上の仕訳を作る処理。</param>
    /// <returns>赤伝と訂正後の伝票。</returns>
    public (SalesSlip Red, SalesSlip Corrected) Correct(
        string redNumber,
        string correctedNumber,
        IReadOnlyList<SlipLineCorrection> corrections,
        SalesOrder? order,
        Func<JournalEntry, JournalEntry> reverseJournal,
        Func<SalesSlip, JournalEntry> createJournal)
    {
        ArgumentNullException.ThrowIfNull(corrections);
        if (!CanCorrect || SalesDate is not { } salesDate)
        {
            throw new DomainException("訂正できるのは、計上済みで請求前の伝票だけです。請求後は、直接売上の金額調整・消費税調整を使ってください。");
        }

        if (corrections.GroupBy(c => c.LineNo).Any(g => g.Count() > 1) || corrections.Any(c => Lines.All(l => l.LineNo != c.LineNo)))
        {
            throw new DomainException("訂正の行が、元の伝票の行と合っていません。画面を開き直してください。");
        }

        var corrected = new SalesSlip
        {
            SlipNumber = correctedNumber,
            CorrectionOfId = Id,
            SalesOrderId = SalesOrderId,
            CustomerId = CustomerId,
            BillingCustomerId = BillingCustomerId,
            ShipmentDate = ShipmentDate,
            IssueDate = IssueDate,
            DeliveryDate = DeliveryDate,
            BillingDate = BillingDate,
            RecognitionBasis = RecognitionBasis,
            Status = SalesSlipStatus.AwaitingAcceptance,
            TaxUnit = TaxUnit,
            TaxRounding = TaxRounding,
            AmountRounding = AmountRounding,
            StaffEmployeeId = StaffEmployeeId,
            DepartmentId = DepartmentId,
            DeliveryName = DeliveryName,
            DeliveryPostalCode = DeliveryPostalCode,
            DeliveryAddress = DeliveryAddress,
            DeliveryPhone = DeliveryPhone,
            Note = Note,
            // 訂正は同じ出荷の直しなので、出荷した時点の内容を引き継ぐ。
            PrintSnapshot = PrintSnapshot,
        };

        var changed = false;
        foreach (var source in Lines.OrderBy(l => l.LineNo))
        {
            var input = corrections.SingleOrDefault(c => c.LineNo == source.LineNo)
                ?? throw new DomainException($"{source.LineNo}行目の入力がありません。");
            // 端数で出荷した行は、数量を変えなければそのままでよい。
            if (input.Quantity < 0 || (input.Quantity != source.Quantity && decimal.Round(input.Quantity, 2) != input.Quantity))
            {
                throw new DomainException($"{source.LineNo}行目：数量は0以上、小数第2位までで入力してください。");
            }

            if (input.Quantity == 0)
            {
                changed = true;
                continue;
            }

            var line = new SalesSlipLine
            {
                LineNo = corrected.Lines.Count + 1,
                OrderLineNo = source.OrderLineNo,
                ProductId = source.ProductId,
                ProductName = source.ProductName,
                Unit = source.Unit,
                BaseUnit = source.BaseUnit,
                ConversionQuantity = source.ConversionQuantity,
                CategoryName = source.CategoryName,
                Behavior = source.Behavior,
                TaxCategory = source.TaxCategory,
                RelatedSlipNumber = source.RelatedSlipNumber,
            };
            corrected.SetValues(line, input.Quantity, input.UnitPrice, input.Amount);
            changed |= line.Quantity != source.Quantity || line.UnitPrice != source.UnitPrice
                || line.Amount != source.Amount || line.TaxDelta != source.TaxDelta;
            corrected.Lines.Add(line);
        }

        if (corrected.Lines.Count == 0)
        {
            throw new DomainException("すべての行を削除する場合は、赤伝で取り消してください。");
        }

        if (!changed)
        {
            throw new DomainException("変更がありません。");
        }

        // 手入力した消費税は、その税率の金額が変わらない場合だけ引き継ぐ。
        var entered = EnteredTaxes()
            .Where(e => corrected.Lines.Where(l => l.TaxCategory == e.Key).Sum(l => l.Amount)
                == Lines.Where(l => l.TaxCategory == e.Key).Sum(l => l.Amount))
            .ToDictionary(e => e.Key, e => e.Value);

        // 元の伝票を打ち消す前に、訂正後の数量が受注残に収まるかを確かめる（途中で失敗して、状態が中途半端に変わらないように）。
        if (order is not null)
        {
            if (order.Status is SalesOrderStatus.Cancelled or SalesOrderStatus.Lost)
            {
                throw new DomainException("取消、失注の受注は出荷できません。");
            }

            foreach (var group in corrected.Lines.GroupBy(l => l.OrderLineNo))
            {
                var orderLine = order.Lines.SingleOrDefault(l => l.LineNo == group.Key)
                    ?? throw new DomainException($"受注に {group.Key} 行目はありません。");
                var available = orderLine.RemainingQuantity + Lines.Where(l => l.OrderLineNo == group.Key).Sum(l => l.BaseQuantity);
                if (group.Sum(l => l.BaseQuantity) > available)
                {
                    throw new DomainException($"{group.Key}行目の出荷数量が受注残（{available:#,##0.#####}{orderLine.BaseUnit}）を超えています。");
                }
            }
        }

        // 先に元の伝票を打ち消して受注残に戻してから、訂正後の数量で出荷し直す。
        var red = Reverse(redNumber, salesDate, order, reverseJournal);
        red.Note = $"{SlipNumber} の訂正（赤伝）";
        if (order is not null)
        {
            foreach (var line in corrected.Lines)
            {
                order.RecordShipment(line.OrderLineNo, line.BaseQuantity);
            }
        }

        corrected.ApplyTax(corrected.CalculateTax(salesDate, entered));
        corrected.Post(salesDate, createJournal);
        return (red, corrected);
    }

    /// <summary>計上前（未検収）の出荷を取り消す。仕訳はないので赤伝は作らない。</summary>
    /// <param name="order">出荷元の受注（直接売上は null）。</param>
    public void CancelShipment(SalesOrder? order)
    {
        if (Status != SalesSlipStatus.AwaitingAcceptance || InvoiceId is not null || Invoice is not null)
        {
            throw new DomainException("出荷の取消ができるのは、請求していない未検収の伝票だけです。");
        }

        ReturnToOrder(order);
        Status = SalesSlipStatus.Cancelled;
    }

    /// <summary>出荷した数量を受注残に戻す。</summary>
    /// <param name="order">出荷元の受注（直接売上は null）。</param>
    private void ReturnToOrder(SalesOrder? order)
    {
        if (SalesOrderId is null)
        {
            return;
        }

        ArgumentNullException.ThrowIfNull(order);
        foreach (var line in Lines)
        {
            order.CancelShipment(line.OrderLineNo, line.BaseQuantity);
        }
    }

    /// <summary>税額の計算結果を、伝票の税率ごとの行と合計に反映する。</summary>
    /// <param name="taxes">税率ごとの計算結果。</param>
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
            row.AdjustmentAmount = tax.AdditionalTax;
        }

        AmountExcludingTax = Taxes.Sum(t => t.AmountExcludingTax);
        TaxAmount = Taxes.Sum(t => t.TaxAmount);
    }
}
