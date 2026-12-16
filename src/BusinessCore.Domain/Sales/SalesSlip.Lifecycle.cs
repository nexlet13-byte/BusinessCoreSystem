using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Sales;

/// <summary>出荷・売上伝票の状態の変化（請求日の変更、計上、赤伝、訂正、出荷取消）。</summary>
public partial class SalesSlip
{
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
}
