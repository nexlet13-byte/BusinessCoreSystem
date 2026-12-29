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

        if (Status != SalesSlipStatus.Posted || SalesDate is not { } salesDate || IsCashSale)
        {
            throw new DomainException("請求日を変えられるのは、計上済みの掛けの伝票だけです。");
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

        ApplyTax(CalculateTax(salesDate, EnteredTaxes()), salesDate);
        SalesDate = salesDate;
        // 請求日の指定がない場合や、計上日より前の指定（検収が後になった場合など）は、計上日にする。
        // 現金売りは請求しないので、請求日は付けない。
        BillingDate = IsCashSale ? null : BillingDate is { } billing && billing > salesDate ? billing : salesDate;
        Status = SalesSlipStatus.Posted;
        // サンプルだけの伝票など、金額が動かない場合は仕訳を作らない。
        if (AmountExcludingTax != 0 || TaxAmount != 0)
        {
            JournalEntry = createJournal(this);
        }
    }

    /// <summary>出荷元の倉庫を決める（在庫を払い出した伝票。出荷を登録する前に呼ぶ）。</summary>
    /// <param name="warehouseId">倉庫の Id。</param>
    public void SetWarehouse(int warehouseId) => WarehouseId = warehouseId;

    /// <summary>
    /// 売上原価の仕訳を付ける。計上済みの伝票に、1回だけ付けられる。
    /// 赤伝は、元の伝票の売上原価の仕訳を打ち消した赤仕訳を付ける。
    /// </summary>
    /// <param name="journal">売上原価の仕訳。</param>
    public void AttachCostJournal(JournalEntry journal)
    {
        ArgumentNullException.ThrowIfNull(journal);
        if (Status != SalesSlipStatus.Posted || CostJournalEntry is not null || CostJournalEntryId is not null)
        {
            throw new DomainException("売上原価の仕訳は、計上済みの伝票に1回だけ付けられます。");
        }

        CostJournalEntry = journal;
    }

    /// <summary>
    /// 現金の得意先の売上にする（計上する前に呼ぶ）。請求日を付けず、請求の対象にしない。
    /// 請求書がなく、納品書を適格請求書として渡すので、消費税の計算単位は、受注の時点の設定にかかわらず伝票にそろえる
    /// （受注のあとに現金へ切り替えた得意先でも、計上の税額は伝票単位で計算し直す）。
    /// </summary>
    public void MarkCashSale()
    {
        if (Status != SalesSlipStatus.AwaitingAcceptance)
        {
            throw new DomainException("現金売りにできるのは、計上前の伝票だけです。");
        }

        IsCashSale = true;
        TaxUnit = TaxCalculationUnit.Slip;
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
        var billingDate = IsCashSale ? null : InvoiceId is null && Invoice is null && BillingDate > date ? BillingDate : date;

        var red = CopyHeader(number);
        red.ShipmentDate = date;
        red.IssueDate = date;
        red.DeliveryDate = date;
        red.BillingDate = billingDate;
        red.SalesDate = date;
        red.Status = SalesSlipStatus.Posted;
        red.ReversalOfId = Id;
        red.Note = $"{SlipNumber} の赤伝";
        red.AmountExcludingTax = -AmountExcludingTax;
        red.TaxAmount = -TaxAmount;
        red.Lines = Lines.Select(l => l.Negated()).ToList();
        red.Taxes = Taxes.Select(t => new SalesSlipTax
        {
            TaxCategory = t.TaxCategory, TaxRate = t.TaxRate, AmountExcludingTax = -t.AmountExcludingTax,
            InclusiveAmount = -t.InclusiveAmount, IncludedTaxAmount = -t.IncludedTaxAmount,
            TaxAmount = -t.TaxAmount, IsAdjusted = t.IsAdjusted, AdjustmentAmount = -t.AdjustmentAmount,
        }).ToList();
        red.JournalEntry = JournalEntry is null ? null : reverseJournal(JournalEntry);
        return red;
    }

    /// <summary>
    /// 元の伝票と同じ得意先・請求先・計上基準・税と端数処理の設定・担当・納品先を持つ、新しい伝票を作る（赤伝と訂正後の伝票の土台）。
    /// 日付・状態・備考・金額は、呼び出し側で決める。伝票の項目を増やすときは、写す項目をここに足す。
    /// </summary>
    /// <param name="number">新しい伝票の番号。</param>
    /// <returns>新しい伝票。</returns>
    private SalesSlip CopyHeader(string number) => new()
    {
        SlipNumber = number,
        SalesOrderId = SalesOrderId,
        CustomerId = CustomerId,
        BillingCustomerId = BillingCustomerId,
        RecognitionBasis = RecognitionBasis,
        TaxUnit = TaxUnit,
        TaxRounding = TaxRounding,
        AmountRounding = AmountRounding,
        IsExportTrade = IsExportTrade,
        StaffEmployeeId = StaffEmployeeId,
        DepartmentId = DepartmentId,
        IsCashSale = IsCashSale,
        WarehouseId = WarehouseId,
        DeliveryName = DeliveryName,
        DeliveryPostalCode = DeliveryPostalCode,
        DeliveryAddress = DeliveryAddress,
        DeliveryPhone = DeliveryPhone,
    };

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

        var corrected = CopyHeader(correctedNumber);
        corrected.CorrectionOfId = Id;
        corrected.ShipmentDate = ShipmentDate;
        corrected.IssueDate = IssueDate;
        corrected.DeliveryDate = DeliveryDate;
        corrected.BillingDate = BillingDate;
        corrected.Status = SalesSlipStatus.AwaitingAcceptance;
        corrected.Note = Note;
        // 訂正は同じ出荷の直しなので、出荷した時点の内容を引き継ぐ。
        corrected.PrintSnapshot = PrintSnapshot;

        var changed = AddCorrectedLines(corrected, corrections);

        if (corrected.Lines.Count == 0)
        {
            throw new DomainException("すべての行を削除する場合は、赤伝で取り消してください。");
        }

        if (!changed)
        {
            throw new DomainException("変更がありません。");
        }

        CheckOrderCapacity(corrected, order);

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

        corrected.ApplyTax(corrected.CalculateTax(salesDate, null), salesDate);
        corrected.Post(salesDate, createJournal);
        return (red, corrected);
    }

    /// <summary>訂正の内容から、訂正後の明細を作って伝票に足す。数量を0にした行は足さない（削除）。</summary>
    /// <param name="corrected">訂正後の伝票。</param>
    /// <param name="corrections">行ごとの訂正内容。</param>
    /// <returns>元の伝票から変わった行（削除を含む）があれば true。</returns>
    private bool AddCorrectedLines(SalesSlip corrected, IReadOnlyList<SlipLineCorrection> corrections)
    {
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

            var line = source.CopyIdentity(corrected.Lines.Count + 1);
            line.CorrectionSourceLineNo = source.LineNo;
            corrected.SetValues(line, input.Quantity, input.UnitPrice, input.Amount);
            changed |= line.Quantity != source.Quantity || line.UnitPrice != source.UnitPrice
                || line.Amount != source.Amount || line.TaxDelta != source.TaxDelta;
            corrected.Lines.Add(line);
        }

        return changed;
    }

    /// <summary>
    /// 元の伝票を打ち消す前に、訂正後の数量が受注残に収まるかを確かめる（途中で失敗して、状態が中途半端に変わらないように）。
    /// </summary>
    /// <param name="corrected">訂正後の伝票。</param>
    /// <param name="order">出荷元の受注（直接売上は null）。</param>
    private void CheckOrderCapacity(SalesSlip corrected, SalesOrder? order)
    {
        if (order is null)
        {
            return;
        }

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
