using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Sales;

/// <summary>出荷・売上伝票の作成（受注からの出荷、直接売上）と、明細の金額の決め方。</summary>
public partial class SalesSlip
{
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
            IsExportTrade = order.IsExportTrade,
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
            slip.AddShipmentLine(order, orderLineNo, quantity, units?.GetValueOrDefault(orderLineNo));
        }

        // 未計上の間も、納品する金額として税額を持つ。税率は計上する日付で決める。
        var taxes = slip.CalculateTax(slip.PlannedSalesDate, enteredTax);
        var error = taxes.Select(t => t.Error).FirstOrDefault(e => e is not null);
        if (error is not null)
        {
            throw new DomainException(error);
        }

        slip.ApplyTax(taxes, slip.PlannedSalesDate);
        return slip;
    }

    /// <summary>
    /// 受注の1行から出荷の明細を作って伝票に足し、受注の出荷済数量を進める。
    /// 受注と違う単位で出荷する場合は、その単位・換算数量・単価を使う。
    /// </summary>
    /// <param name="order">出荷する受注。</param>
    /// <param name="orderLineNo">受注の行番号。</param>
    /// <param name="quantity">出荷数量。</param>
    /// <param name="unit">受注と違う単位（同じ単位なら null）。</param>
    private void AddShipmentLine(SalesOrder order, int orderLineNo, decimal quantity, ShipmentUnit? unit)
    {
        var source = order.Lines.SingleOrDefault(l => l.LineNo == orderLineNo)
            ?? throw new DomainException($"受注に {orderLineNo} 行目はありません。");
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
        var amount = ShipmentAmount(source, quantity, unit, AmountRounding);
        Lines.Add(new SalesSlipLine
        {
            LineNo = Lines.Count + 1,
            OrderLineNo = orderLineNo,
            ProductId = source.ProductId,
            CategoryName = source.Behavior == LineBehavior.Normal ? "売上" : source.CategoryName,
            Behavior = source.Behavior,
            // 数量×単価と合わない金額（直した金額、違う単位で出荷したときの端数）は、訂正しても保つ。
            IsAmountOverridden = amount != SalesOrderLine.CalculateAmount(quantity, unitPrice, AmountRounding, source.Behavior),
            ProductName = source.ProductName,
            Unit = unit?.Unit ?? source.Unit,
            BaseUnit = source.BaseUnit,
            ConversionQuantity = conversion,
            Quantity = quantity,
            UnitPrice = unitPrice,
            IsTaxInclusive = source.IsTaxInclusive,
            TaxCategory = source.TaxCategory,
            Amount = amount,
            NetAmount = amount,
        });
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
    /// <param name="isExportTrade">輸出免税の取引か。</param>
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
        DateOnly? billingDate = null,
        bool isExportTrade = false)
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
            IsExportTrade = isExportTrade,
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
                IsTaxInclusive = line.IsTaxInclusive,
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

        slip.ApplyTax(taxes, salesDate);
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
        if (line.IsTaxInclusive && (!line.TaxCategory.IsTaxable() || line.Behavior == LineBehavior.TaxAdjust))
        {
            throw new DomainException($"{no}行目：税込単価にできるのは、課税の区分の明細（消費税調整を除く）だけです。");
        }

        if (line.Behavior.IsAdjustment())
        {
            if (amount is not { } value || value == 0 || value != decimal.Truncate(value))
            {
                throw new DomainException($"{no}行目：調整する額を円単位で入力してください（マイナスも指定できます）。");
            }

            var taxOnly = line.Behavior == LineBehavior.TaxAdjust;
            if (taxOnly && !line.TaxCategory.IsTaxable())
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
}
