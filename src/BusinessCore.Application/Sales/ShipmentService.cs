using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Billing;
using BusinessCore.Application.Accounting;
using BusinessCore.Application.Common;
using BusinessCore.Application.Lookup;
using BusinessCore.Application.Reports;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Sales;

/// <summary>
/// 受注からの出荷の準備・プレビュー・登録。基準によっては売上の計上まで行う。
/// 在庫管理の商品を出荷するときは、出荷の登録と同じトランザクションで在庫を払い出し、売上原価を決める。
/// </summary>
/// <param name="db">データベース。</param>
/// <param name="numbers">伝票番号の採番。</param>
/// <param name="timeProvider">現在時刻の提供元。</param>
/// <param name="submissions">二重登録の防止。</param>
/// <param name="posting">売上の計上と保存の共通処理。</param>
/// <param name="inventory">在庫と売上伝票のつなぎ（払出と売上原価）。</param>
public sealed class ShipmentService(
    IAppDbContext db, IDocumentNumberGenerator numbers, TimeProvider timeProvider, SubmissionGuard submissions, SalesPosting posting,
    SalesInventoryService inventory)
{
    /// <summary>出荷の画面の内容と初期値。受注残のすべてを出荷する状態にする。</summary>
    /// <param name="orderId">受注の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>出荷できる内容と入力の初期値。</returns>
    public async Task<(ShipSource Source, SalesSlipInput Input)> PrepareAsync(int orderId, CancellationToken ct = default)
    {
        var order = await SalesPosting.FindOrderAsync(db.SalesOrders.AsNoTracking(), orderId, ct);
        if (order.Status is SalesOrderStatus.Cancelled or SalesOrderStatus.Shipped or SalesOrderStatus.Lost)
        {
            throw new DomainException("取消、出荷済、失注の受注は出荷できません。");
        }

        var source = await GetSourceAsync(order, ct);
        var today = timeProvider.Today();

        // 受注をそのまま全部出荷する場合は、受注で調整した消費税を引き継ぐ。
        var wholeOrder = order.Lines.All(l => l.ShippedQuantity == 0);
        var shipment = today < order.OrderDate ? order.OrderDate : today;
        var input = new SalesSlipInput
        {
            OrderId = order.Id,
            IssueDate = shipment,
            ShipmentDate = shipment,
            // 納品日の初期値は希望納期（過ぎていれば出荷日）。
            DeliveryDate = order.RequestedDeliveryDate is { } requested && requested > shipment ? requested : shipment,
            OrderRowVersion = Convert.ToBase64String(order.RowVersion),
            // 倉庫の初期値は、受注に指定した倉庫、なければ会社マスタの既定の倉庫。
            WarehouseId = source.HasStockLines ? order.WarehouseId ?? await inventory.DefaultWarehouseIdAsync(ct) : null,
            Lines = source.Lines.Select(DefaultShipLine).ToList(),
            TaxAdjustments = wholeOrder
                ? order.TaxAdjustments.Select(a => new TaxAdjustmentInput { TaxCategory = a.TaxCategory, TaxAmount = a.TaxAmount }).ToList()
                : [],
        };
        return (source, input);
    }

    /// <summary>受注残のすべてを出荷する初期値。受注の単位で端数なく表せればその単位、表せなければ基準単位。</summary>
    /// <param name="line">出荷できる受注の行。</param>
    /// <returns>出荷する行の初期値。</returns>
    private static ShipLineInput DefaultShipLine(ShipSourceLine line)
    {
        var inOrderUnit = line.RemainingQuantity / line.ConversionQuantity;
        return decimal.Round(inOrderUnit, 2) == inOrderUnit
            ? new ShipLineInput { OrderLineNo = line.OrderLineNo, Quantity = inOrderUnit }
            : new ShipLineInput { OrderLineNo = line.OrderLineNo, Quantity = line.RemainingQuantity, Unit = line.BaseUnit };
    }

    /// <summary>出荷の画面に表示する受注の内容を返す。</summary>
    /// <param name="orderId">受注の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>受注の内容。</returns>
    public async Task<ShipSource> GetSourceAsync(int orderId, CancellationToken ct = default)
        => await GetSourceAsync(await SalesPosting.FindOrderAsync(db.SalesOrders.AsNoTracking(), orderId, ct), ct);

    /// <summary>入力中の出荷数量から合計を計算する（画面のプレビュー用）。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>合計と税額。</returns>
    public async Task<SalesOrderTotals> PreviewAsync(SalesSlipInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var order = await SalesPosting.FindOrderAsync(db.SalesOrders.AsNoTracking(), input.OrderId, ct);
        // 税率は計上する日付で決める。
        var basis = await db.Customers.Where(c => c.Id == order.CustomerId).Select(c => c.RevenueRecognitionBasis).SingleAsync(ct);
        var shipmentDate = input.ShipmentDate ?? timeProvider.Today();
        var date = basis switch
        {
            Domain.Masters.RevenueRecognitionBasis.SalesDate => input.IssueDate ?? shipmentDate,
            Domain.Masters.RevenueRecognitionBasis.Delivery => input.DeliveryDate ?? shipmentDate,
            _ => shipmentDate,
        };

        var units = ShipUnits(order, input.Lines, await UnitOptionsAsync(order, ct), strict: false);
        var lines =
            from entered in input.Lines
            join line in order.Lines on entered.OrderLineNo equals line.LineNo
            where entered.Quantity is > 0 and <= 999999
            select new TaxableLine(
                SalesSlip.ShipmentAmount(line, entered.Quantity!.Value, units.GetValueOrDefault(line.LineNo), order.AmountRounding),
                TaxRateTable.Get(line.TaxCategory, date), line.IsTaxInclusive);

        return new SalesOrderTotals(SalesTax.Calculate(lines, order.Settings, SalesPosting.Entered(input)), order.Settings);
    }

    /// <summary>出荷を登録する（基準によっては売上も計上する）。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>伝票の Id。</returns>
    public async Task<int> CreateAsync(SalesSlipInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (await submissions.FindAsync(input.SubmissionToken, SubmissionKind.SalesSlip, ct) is { } existing)
        {
            return existing;
        }

        var shipmentDate = input.ShipmentDate ?? throw new DomainException("出荷日を入力してください。");
        if (input.Lines.GroupBy(l => l.OrderLineNo).Any(g => g.Count() > 1))
        {
            throw new DomainException("同じ受注の行が、出荷の行に重複しています。画面を開き直してください。");
        }

        var quantities = input.Lines
            .GroupBy(l => l.OrderLineNo)
            .ToDictionary(g => g.Key, g => g.Sum(l => l.Quantity ?? 0));

        string? slipNumber = null;
        SalesSlip? saved = null;

        // 在庫の払出・売上原価の仕訳・伝票・受注残を、1つのトランザクションで保存する（再試行のときは、全体をやり直す）。
        return await submissions.SaveAsync(
            async () => await db.ExecuteInTransactionAsync(
                async token =>
                {
                    var order = await SalesPosting.FindOrderAsync(db.SalesOrders, input.OrderId, token);
                    var customer = await db.Customers.AsNoTracking().SingleAsync(c => c.Id == order.CustomerId, token);
                    slipNumber = await numbers.NextAsync(DocumentType.SalesSlip, token);

                    var slip = SalesSlip.Ship(
                        slipNumber, order, quantities, shipmentDate,
                        customer.RevenueRecognitionBasis, customer.BillingCustomerId ?? customer.Id, SalesPosting.Entered(input), input.Note,
                        issueDate: input.IssueDate ?? (timeProvider.Today() < order.OrderDate ? order.OrderDate : timeProvider.Today()),
                        deliveryDate: input.DeliveryDate,
                        billingDate: input.BillingDate,
                        units: ShipUnits(order, input.Lines, await UnitOptionsAsync(order, token), strict: true));

                    // 在庫管理の商品は、出荷日に払い出して、行の原価を決める（検収基準でも、出荷した時点で在庫から出る）。
                    // サンプルは払い出して見本品費にし、返品は在庫に戻す（廃棄を選んだ行は在庫も原価も動かさない）。
                    await inventory.IssueAsync(
                        slip, input.WarehouseId, shipmentDate,
                        line => input.Lines.FirstOrDefault(i => i.OrderLineNo == line.OrderLineNo)?.ReturnToStock ?? true, token);

                    // 検収基準以外は、登録した時点で基準の日付の売上にする（納品日が先の日付でも）。
                    if (slip.RecognitionBasis != Domain.Masters.RevenueRecognitionBasis.Acceptance)
                    {
                        SalesPosting.CheckBillingDate(input.BillingDate, slip.PlannedSalesDate);
                        await posting.PostAsync(slip, slip.PlannedSalesDate, token);
                    }

                    await posting.RecordPrintSnapshotAsync(slip, token);
                    db.SalesSlips.Add(slip);
                    // 受注残が変わるので受注も更新し、同じ受注の同時出荷を行バージョンで防ぐ。
                    db.MarkModified(order);
                    if (!string.IsNullOrEmpty(input.OrderRowVersion))
                    {
                        db.SetOriginalRowVersion(order, input.OrderRowVersion);
                    }

                    submissions.Record(input.SubmissionToken, SubmissionKind.SalesSlip, slip.SlipNumber);
                    await posting.SaveAsync(token);
                    saved = slip;
                    return 0;
                },
                async token => slipNumber is not null && await db.SalesSlips.AnyAsync(s => s.SlipNumber == slipNumber, token),
                ct),
            input.SubmissionToken, SubmissionKind.SalesSlip, () => saved!.Id, ct);
    }

    /// <summary>受注から出荷の画面に表示する内容を作る。</summary>
    /// <param name="order">受注。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>受注の内容。</returns>
    private async Task<ShipSource> GetSourceAsync(SalesOrder order, CancellationToken ct)
    {
        var customer = await db.Customers.AsNoTracking().SingleAsync(c => c.Id == order.CustomerId, ct);
        var productIds = order.Lines.Select(l => l.ProductId).OfType<int>().ToList();
        var codes = await db.Products.Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Code, ct);
        var options = await UnitOptionsAsync(order, ct);
        var stockIds = await inventory.StockProductIdsAsync(productIds, ct);

        return new ShipSource(
            order.Id, order.OrderNumber, order.OrderDate, customer.Code, customer.Name, order.DeliveryName,
            customer.RevenueRecognitionBasis,
            order.Lines.OrderBy(l => l.LineNo)
                .Select(l => new ShipSourceLine(
                    l.LineNo, codes.GetValueOrDefault(l.ProductId ?? 0, string.Empty), l.ProductName, l.Unit, l.UnitPrice, l.Quantity, l.ShippedQuantity,
                    l.RemainingQuantity, l.BaseUnit, l.ConversionQuantity, options[l.LineNo], l.IsTaxInclusive,
                    l.Behavior == LineBehavior.Return && l.ProductId is { } id && stockIds.Contains(id)))
                .ToList(),
            customer.Id,
            order.RequestedDeliveryDate,
            stockIds.Count > 0);
    }

    /// <summary>
    /// 行ごとに、出荷で選べる単位（受注の単位、基準単位、商品に登録した単位）。
    /// 単価は、受注の単価を基準単位あたりに直して換算数量を掛けた値（小数3桁）。
    /// </summary>
    /// <param name="order">受注。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>受注の行番号ごとの選べる単位。</returns>
    private async Task<Dictionary<int, IReadOnlyList<UnitOption>>> UnitOptionsAsync(SalesOrder order, CancellationToken ct)
    {
        var productIds = order.Lines.Select(l => l.ProductId).OfType<int>().ToList();
        var extra = await db.ProductUnits.AsNoTracking().Where(u => productIds.Contains(u.ProductId)).OrderBy(u => u.DisplayOrder).ToListAsync(ct);
        var names = await db.Units.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Name, ct);

        return order.Lines.ToDictionary(l => l.LineNo, l =>
        {
            var perBase = l.UnitPrice / l.ConversionQuantity;
            UnitOption Of(string name, decimal conversion)
                => new(name, conversion, Math.Round(perBase * conversion, 3, MidpointRounding.AwayFromZero));

            var list = new List<UnitOption> { new(l.Unit, l.ConversionQuantity, l.UnitPrice), Of(l.BaseUnit, 1) };
            list.AddRange(extra.Where(u => u.ProductId == l.ProductId).Select(u => Of(names[u.UnitId], u.ConversionQuantity)));
            return (IReadOnlyList<UnitOption>)list.DistinctBy(o => o.Name).ToList();
        });
    }

    /// <summary>入力した単位を、受注と違う単位で出荷する行の指定にする。受注と同じ単位は含めない。</summary>
    /// <param name="order">受注。</param>
    /// <param name="lines">入力した出荷の行。</param>
    /// <param name="options">受注の行番号ごとの選べる単位。</param>
    /// <param name="strict">true なら選べない単位をエラーにする（プレビューでは無視する）。</param>
    /// <returns>受注の行番号ごとの出荷の単位。</returns>
    private static Dictionary<int, ShipmentUnit> ShipUnits(
        SalesOrder order, IReadOnlyList<ShipLineInput> lines, Dictionary<int, IReadOnlyList<UnitOption>> options, bool strict)
    {
        var result = new Dictionary<int, ShipmentUnit>();
        foreach (var entered in lines.Where(l => !string.IsNullOrWhiteSpace(l.Unit)))
        {
            var name = entered.Unit!.Trim();
            var line = order.Lines.SingleOrDefault(l => l.LineNo == entered.OrderLineNo);
            if (line is null || name == line.Unit)
            {
                continue;
            }

            var option = options[line.LineNo].FirstOrDefault(o => o.Name == name);
            if (option is null)
            {
                if (strict)
                {
                    throw new DomainException($"受注{line.LineNo}行目：単位「{name}」では出荷できません。");
                }

                continue;
            }

            result[line.LineNo] = new ShipmentUnit(option.Name, option.ConversionQuantity, option.UnitPrice);
        }

        return result;
    }
}
