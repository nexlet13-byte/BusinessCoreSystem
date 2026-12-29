using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Lookup;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Purchasing;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Purchasing;

/// <summary>発注の登録・変更・取消・照会と、入荷予定（発注残のある明細）の一覧。</summary>
/// <param name="db">データベース。</param>
/// <param name="numbers">伝票番号の採番。</param>
/// <param name="timeProvider">現在時刻の提供元。</param>
/// <param name="submissions">二重登録の防止。</param>
public sealed class PurchaseOrderService(IAppDbContext db, IDocumentNumberGenerator numbers, TimeProvider timeProvider, SubmissionGuard submissions)
{
    /// <summary>画面の入力欄の、数量の上限（合計のプレビューでも同じ上限を使い、桁あふれを防ぐ）。</summary>
    private const decimal MaxQuantity = 999_999m;

    /// <summary>画面の入力欄の、単価の上限。</summary>
    private const decimal MaxUnitPrice = 999_999_999m;

    /// <summary>入荷予定の1ページの件数。</summary>
    private const int SchedulePageSize = 20;

    /// <summary>発注を検索する。</summary>
    /// <param name="search">検索条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧の1ページ分。</returns>
    public Task<PagedResult<PurchaseOrderListItem>> SearchAsync(PurchaseOrderSearch search, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(search);

        var query =
            from o in db.PurchaseOrders.AsNoTracking()
            join s in db.Suppliers.AsNoTracking() on o.SupplierId equals s.Id
            join w in db.Warehouses.AsNoTracking() on o.WarehouseId equals w.Id
            select new { Order = o, Supplier = s, Warehouse = w };

        var orderNumber = MasterLookupService.NormalizeCode(search.OrderNumber);
        if (orderNumber.Length > 0)
        {
            query = query.Where(x => x.Order.OrderNumber.Contains(orderNumber));
        }

        var supplierCode = MasterLookupService.NormalizeCode(search.SupplierCode);
        if (supplierCode.Length > 0)
        {
            query = query.Where(x => x.Supplier.Code == supplierCode);
        }

        if (search.Status is { } status)
        {
            query = query.Where(x => x.Order.Status == status);
        }

        if (search.From is { } from)
        {
            query = query.Where(x => x.Order.OrderDate >= from);
        }

        if (search.To is { } to)
        {
            query = query.Where(x => x.Order.OrderDate <= to);
        }

        return query
            .OrderByDescending(x => x.Order.OrderNumber)
            .Select(x => new PurchaseOrderListItem(
                x.Order.Id, x.Order.OrderNumber, x.Order.OrderDate, x.Order.ExpectedDate, x.Supplier.Name, x.Warehouse.Code + " " + x.Warehouse.Name,
                x.Order.Lines.Sum(l => l.Amount), x.Order.Status))
            .ToPagedResultAsync(search.Page, cancellationToken: ct);
    }

    /// <summary>一覧を開いたときの検索条件。発注日は1ヵ月前から当日まで。</summary>
    /// <returns>検索条件。</returns>
    public PurchaseOrderSearch DefaultSearch()
    {
        var today = timeProvider.Today();
        return new PurchaseOrderSearch(From: today.AddMonths(-1), To: today);
    }

    /// <summary>発注の詳細を返す。</summary>
    /// <param name="id">発注の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>詳細。</returns>
    /// <exception cref="NotFoundException">発注がないとき。</exception>
    public async Task<PurchaseOrderDetail> GetDetailAsync(int id, CancellationToken ct = default)
    {
        var order = await FindAsync(db.PurchaseOrders.AsNoTracking(), id, ct);
        var supplier = await db.Suppliers.AsNoTracking().SingleAsync(s => s.Id == order.SupplierId, ct);
        var warehouse = await db.Warehouses.AsNoTracking().Where(w => w.Id == order.WarehouseId).Select(w => w.Code + " " + w.Name).SingleAsync(ct);
        var productIds = order.Lines.Select(l => l.ProductId).ToList();
        var codes = await db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Code, ct);
        var lineIds = order.Lines.Select(l => l.Id).ToList();
        var hasReceivingHistory = await HasReceivingHistoryAsync(lineIds, ct);
        var receivings = (await db.Receivings.AsNoTracking()
                .Where(r => r.Lines.Any(l => l.PurchaseOrderLineId != null && lineIds.Contains(l.PurchaseOrderLineId.Value)))
                .OrderBy(r => r.ReceivingDate).ThenBy(r => r.Id)
                .Select(r => new PurchaseOrderReceivingItem(r.Id, r.ReceivingNumber, r.ReceivingDate, r.Status))
                .ToListAsync(ct));

        return new PurchaseOrderDetail(
            order.Id, order.OrderNumber, order.OrderDate, order.ExpectedDate, supplier.Code, supplier.Name, warehouse, order.Note, order.Status,
            order.CanModify && !hasReceivingHistory, order.CanModify, order.CanReceive, receivings,
            order.Lines.OrderBy(l => l.LineNo).Select(l => new PurchaseOrderLineDetail(
                l.LineNo, codes.GetValueOrDefault(l.ProductId, string.Empty), l.ProductName, l.Unit, l.Quantity, l.ConversionQuantity, l.BaseUnit,
                l.UnitPrice, l.TaxCategory, l.Amount, l.RemainingQuantity, l.ReceivedQuantity)).ToList(),
            new SalesOrderTotals(order.CalculateTax(), order.Settings),
            order.CreatedBy, BusinessCalendar.ToJapanTime(order.CreatedAt), Convert.ToBase64String(order.RowVersion));
    }

    /// <summary>新規登録の画面の初期値を作る。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>入力内容。</returns>
    public async Task<PurchaseOrderInput> NewInputAsync(CancellationToken ct = default)
        => new()
        {
            OrderDate = timeProvider.Today(),
            WarehouseId = (await db.CompanyProfiles.AsNoTracking().OrderBy(p => p.Id).FirstOrDefaultAsync(ct))?.DefaultWarehouseId,
            Lines = [new PurchaseOrderLineInput()],
        };

    /// <summary>変更の画面の入力内容を返す。</summary>
    /// <param name="id">発注の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>発注番号と入力内容。</returns>
    /// <exception cref="DomainException">変更できない発注のとき。</exception>
    public async Task<(string OrderNumber, PurchaseOrderInput Input)> GetForEditAsync(int id, CancellationToken ct = default)
    {
        var order = await FindAsync(db.PurchaseOrders.AsNoTracking(), id, ct);
        await EnsureNoReceivingHistoryAsync(order, ct);
        if (!order.CanModify)
        {
            throw new DomainException(order.Status == PurchaseOrderStatus.Cancelled ? "取り消した発注は変更できません。" : "入荷が始まった発注は変更できません。");
        }

        return (order.OrderNumber, new PurchaseOrderInput
        {
            OrderId = order.Id,
            SupplierId = order.SupplierId,
            WarehouseId = order.WarehouseId,
            OrderDate = order.OrderDate,
            ExpectedDate = order.ExpectedDate,
            Note = order.Note,
            Lines = order.Lines.OrderBy(l => l.LineNo)
                .Select(l => new PurchaseOrderLineInput
                {
                    ProductId = l.ProductId, Quantity = l.Quantity, ProductUnit = l.Unit, ConversionQuantity = l.ConversionQuantity, UnitPrice = l.UnitPrice,
                })
                .ToList(),
            RowVersion = Convert.ToBase64String(order.RowVersion),
        });
    }

    /// <summary>発注を登録する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>発注の Id。</returns>
    public async Task<int> CreateAsync(PurchaseOrderInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        // 同じ送信番号で登録済みなら、二重に登録せず、登録済みの発注を返す。
        if (await submissions.FindAsync(input.SubmissionToken, SubmissionKind.PurchaseOrder, ct) is { } existing)
        {
            return existing;
        }

        var order = new PurchaseOrder();
        await ApplyAsync(order, input, ct);
        order.OrderNumber = await numbers.NextAsync(DocumentType.PurchaseOrder, ct);

        db.PurchaseOrders.Add(order);
        submissions.Record(input.SubmissionToken, SubmissionKind.PurchaseOrder, order.OrderNumber);
        return await submissions.SaveAsync(
            () => db.SaveChangesAsync(ct), input.SubmissionToken, SubmissionKind.PurchaseOrder, () => order.Id, ct);
    }

    /// <summary>発注を打ち切る（残りは入荷しないことにする）。一部入荷の発注だけできる。</summary>
    /// <param name="id">発注の Id。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    /// <exception cref="DomainException">一部入荷でないとき。</exception>
    public async Task CloseAsync(int id, string rowVersion, CancellationToken ct = default)
    {
        var order = await FindAsync(db.PurchaseOrders, id, ct);
        order.Close();
        await SaveWithConcurrencyCheckAsync(order, rowVersion, ct);
    }

    /// <summary>発注を変更する。</summary>
    /// <param name="id">発注の Id。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task UpdateAsync(int id, PurchaseOrderInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        var order = await FindAsync(db.PurchaseOrders, id, ct);
        await EnsureNoReceivingHistoryAsync(order, ct);
        await ApplyAsync(order, input, ct);

        // 明細だけを変えた場合も発注の行バージョンが進むように、発注を更新対象にする。
        db.MarkModified(order);
        await SaveWithConcurrencyCheckAsync(order, input.RowVersion, ct);
    }

    /// <summary>入荷の記録（取り消した入荷を含む）がある発注かを調べる。</summary>
    /// <param name="lineIds">発注明細の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>ある場合は true。</returns>
    private Task<bool> HasReceivingHistoryAsync(List<int> lineIds, CancellationToken ct)
        => db.Receivings.AnyAsync(r => r.Lines.Any(l => l.PurchaseOrderLineId != null && lineIds.Contains(l.PurchaseOrderLineId.Value)), ct);

    /// <summary>
    /// 入荷の記録がある発注の変更を断る。行を消したり商品を替えたりすると、入荷の明細が指す発注明細がなくなる（取り消した入荷も履歴として指している）。
    /// </summary>
    /// <param name="order">発注。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    /// <exception cref="DomainException">入荷の記録があるとき。</exception>
    private async Task EnsureNoReceivingHistoryAsync(PurchaseOrder order, CancellationToken ct)
    {
        if (order.CanModify && await HasReceivingHistoryAsync(order.Lines.Select(l => l.Id).ToList(), ct))
        {
            throw new DomainException("入荷の記録がある発注は変更できません（入荷を取り消した後も同じです）。取り消して、発注し直してください。");
        }
    }

    /// <summary>発注を取り消す。</summary>
    /// <param name="id">発注の Id。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task CancelAsync(int id, string rowVersion, CancellationToken ct = default)
    {
        var order = await FindAsync(db.PurchaseOrders, id, ct);
        order.Cancel();
        await SaveWithConcurrencyCheckAsync(order, rowVersion, ct);
    }

    /// <summary>入力中の明細から合計を計算する（画面のプレビュー用）。入力が済んでいない行は無視する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>合計と税額。</returns>
    public async Task<SalesOrderTotals> PreviewTotalsAsync(PurchaseOrderInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        var existing = input.OrderId is { } orderId
            ? await db.PurchaseOrders.AsNoTracking().Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == orderId, ct)
            : null;
        var supplier = await db.Suppliers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == input.SupplierId, ct);
        var settings = await SettingsForAsync(existing, supplier, ct);
        var orderDate = input.OrderDate ?? timeProvider.Today();
        // 入力が済んでいない行と、入力欄の上限を超えた行は、合計に入れない（検証のエラーは、保存のときに出す）。
        var productIds = input.Lines.Select(l => l.ProductId).OfType<int>().Distinct().ToList();
        var categories = await db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.TaxCategory, ct);
        var lines = new List<TaxableLine>();
        for (var i = 0; i < input.Lines.Count; i++)
        {
            var l = input.Lines[i];
            if (l is not { ProductId: { } productId, Quantity: > 0 and <= MaxQuantity, UnitPrice: >= 0 and <= MaxUnitPrice } || !categories.TryGetValue(productId, out var category))
            {
                continue;
            }

            // 変更中の発注の行は、保存される税区分（発注時点の区分）で計算する。
            var before = existing is null ? null : BeforeLineFor(existing.Lines, input.Lines, i);
            try
            {
                lines.Add(new TaxableLine(
                    Rounding.ToYen(l.Quantity!.Value * l.UnitPrice!.Value, settings.AmountRounding),
                    TaxRateTable.Get(before?.TaxCategory ?? category, orderDate)));
            }
            catch (DomainException)
            {
                // 発注日に税率がない（制度より前の日付）。プレビューは出さず、保存のときに、日付のエラーとして知らせる。
                return new SalesOrderTotals(SalesTax.Calculate([], settings), settings);
            }
        }

        return new SalesOrderTotals(SalesTax.Calculate(lines, settings), settings);
    }

    /// <summary>入荷予定（発注残のある明細）を、納期の順に返す。納期のないものは最後。</summary>
    /// <param name="search">検索条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧の1ページ分。</returns>
    public async Task<PagedResult<ReceiptScheduleItem>> ScheduleAsync(ReceiptScheduleSearch search, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(search);

        var today = timeProvider.Today();
        var query =
            from l in db.PurchaseOrders.AsNoTracking()
                .Where(o => o.Status == PurchaseOrderStatus.Ordered || o.Status == PurchaseOrderStatus.PartiallyReceived)
                .SelectMany(o => o.Lines.Where(l => l.Quantity * l.ConversionQuantity > l.ReceivedQuantity).Select(l => new { Order = o, Line = l }))
            join s in db.Suppliers.AsNoTracking() on l.Order.SupplierId equals s.Id
            join w in db.Warehouses.AsNoTracking() on l.Order.WarehouseId equals w.Id
            join p in db.Products.AsNoTracking() on l.Line.ProductId equals p.Id
            select new { l.Order, l.Line, Supplier = s, Warehouse = w, Product = p };

        var supplierCode = MasterLookupService.NormalizeCode(search.SupplierCode);
        if (supplierCode.Length > 0)
        {
            query = query.Where(x => x.Supplier.Code == supplierCode);
        }

        if (search.WarehouseId is { } warehouseId)
        {
            query = query.Where(x => x.Order.WarehouseId == warehouseId);
        }

        if (search.From is { } from)
        {
            query = query.Where(x => x.Order.ExpectedDate != null && x.Order.ExpectedDate >= from);
        }

        if (search.To is { } to)
        {
            query = query.Where(x => x.Order.ExpectedDate != null && x.Order.ExpectedDate <= to);
        }

        return await query
            .OrderBy(x => x.Order.ExpectedDate == null).ThenBy(x => x.Order.ExpectedDate).ThenBy(x => x.Order.OrderNumber).ThenBy(x => x.Line.LineNo)
            .Select(x => new ReceiptScheduleItem(
                x.Order.Id, x.Order.OrderNumber, x.Line.LineNo, x.Order.ExpectedDate, x.Supplier.Name, x.Warehouse.Code + " " + x.Warehouse.Name,
                x.Product.Code, x.Line.ProductName, x.Line.Unit, x.Line.Quantity, x.Line.Quantity * x.Line.ConversionQuantity - x.Line.ReceivedQuantity, x.Line.BaseUnit,
                x.Order.ExpectedDate != null && x.Order.ExpectedDate < today))
            .ToPagedResultAsync(search.Page, SchedulePageSize, ct);
    }

    /// <summary>入力内容を確かめて発注に反映する。</summary>
    /// <param name="order">反映先。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task ApplyAsync(PurchaseOrder order, PurchaseOrderInput input, CancellationToken ct)
    {
        var supplierId = input.SupplierId ?? throw new DomainException("仕入先を選択してください。");
        var warehouseId = input.WarehouseId ?? throw new DomainException("入荷先の倉庫を選択してください。");
        var orderDate = input.OrderDate ?? throw new DomainException("発注日を入力してください。");

        var supplier = await db.Suppliers.AsNoTracking().SingleOrDefaultAsync(s => s.Id == supplierId, ct);
        if (supplier is null || (!supplier.IsActive && order.SupplierId != supplierId))
        {
            throw new DomainException("選択した仕入先は使えません。");
        }

        var warehouse = await db.Warehouses.AsNoTracking().SingleOrDefaultAsync(w => w.Id == warehouseId, ct);
        if (warehouse is null || (!warehouse.IsActive && order.WarehouseId != warehouseId))
        {
            throw new DomainException("選択した倉庫は使えません。");
        }

        var specs = await BuildLinesAsync(input.Lines, order.Lines, ct);
        order.SetContents(supplierId, warehouseId, orderDate, input.ExpectedDate, input.Note, specs, await SettingsForAsync(order, supplier, ct));
    }

    /// <summary>入力した明細を、保存する内容にする。商品と単位をマスタで確かめる。</summary>
    /// <param name="input">入力した明細。</param>
    /// <param name="existing">変更前の明細（同じ商品の行は、当時の品名と税区分を引き継ぐ）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>明細の内容。</returns>
    private async Task<List<PurchaseOrderLineSpec>> BuildLinesAsync(List<PurchaseOrderLineInput> input, IReadOnlyList<PurchaseOrderLine> existing, CancellationToken ct)
    {
        var productIds = input.Select(l => l.ProductId).OfType<int>().Distinct().ToList();
        var products = await db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var extraUnits = await db.ProductUnits.AsNoTracking().Where(u => productIds.Contains(u.ProductId)).ToListAsync(ct);
        var unitIds = products.Values.Select(p => p.UnitId).Concat(extraUnits.Select(u => u.UnitId)).Distinct().ToList();
        var units = await db.Units.AsNoTracking().Where(u => unitIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);

        var specs = new List<PurchaseOrderLineSpec>();
        for (var i = 0; i < input.Count; i++)
        {
            var line = input[i];
            var lineNo = i + 1;
            if (line.ProductId is not { } productId || !products.TryGetValue(productId, out var product))
            {
                throw new DomainException($"{lineNo}行目：商品を選択してください。");
            }

            // 変更前の行（同じ商品の、n 番目の行）なら、当時の品名・税区分・基準単位を引き継ぐ（今は使えない商品でも、そのまま残せる）。
            // 途中の行を消しても、残した行の対応がずれない。
            var before = BeforeLineFor(existing, input, i);
            if (before is null && !product.IsActive)
            {
                throw new DomainException($"{lineNo}行目：選択した商品は使えません。");
            }

            if (before is null && product.InventoryControl == InventoryControl.None)
            {
                throw new DomainException($"{lineNo}行目：在庫を管理しない商品は発注できません。経費などは、仕入先の請求書（仕入）で入力します。");
            }

            var baseUnit = before?.BaseUnit is { Length: > 0 } ? before.BaseUnit : units[product.UnitId];
            var (unit, conversion) = ChooseUnit(line.ProductUnit, line.ConversionQuantity, lineNo, before?.Unit, before?.ConversionQuantity ?? 1, baseUnit, productId, extraUnits, units);
            specs.Add(new PurchaseOrderLineSpec(
                productId, before?.ProductName ?? product.Name, unit, baseUnit, conversion, line.Quantity ?? 0, line.UnitPrice ?? -1,
                before?.TaxCategory ?? product.TaxCategory));
        }

        return specs;
    }

    /// <summary>入力した明細に対応する、変更前の明細。同じ商品の n 番目の行どうしを対応させる。</summary>
    /// <param name="existing">変更前の明細。</param>
    /// <param name="input">入力した明細。</param>
    /// <param name="index">入力した明細の添字（0から）。</param>
    /// <returns>変更前の明細（なければ null）。</returns>
    private static PurchaseOrderLine? BeforeLineFor(IReadOnlyList<PurchaseOrderLine> existing, List<PurchaseOrderLineInput> input, int index)
    {
        var productId = input[index].ProductId;
        if (productId is null)
        {
            return null;
        }

        var nth = input.Take(index + 1).Count(l => l.ProductId == productId);
        return existing.Where(l => l.ProductId == productId).OrderBy(l => l.LineNo).Skip(nth - 1).FirstOrDefault();
    }

    /// <summary>
    /// 明細の単位と換算数量。単位の指定がなければ基準単位。
    /// 基準単位の換算数量は1。ほかの単位は、入力した換算数量（空ならマスタの値）。
    /// </summary>
    /// <param name="unitName">選んだ単位の名称（空なら基準単位）。</param>
    /// <param name="conversionInput">入力した換算数量（空ならマスタの値）。</param>
    /// <param name="lineNo">行番号（エラーメッセージ用）。</param>
    /// <param name="beforeUnit">変更前の同じ行の単位（なければ null。マスタから外れていても引き継ぐ）。</param>
    /// <param name="beforeConversion">変更前の同じ行の換算数量。</param>
    /// <param name="baseUnit">基準単位。</param>
    /// <param name="productId">商品の Id。</param>
    /// <param name="extraUnits">商品の追加の単位。</param>
    /// <param name="units">単位の Id と名称。</param>
    /// <returns>単位と換算数量。</returns>
    internal static (string Unit, decimal Conversion) ChooseUnit(
        string? unitName, decimal? conversionInput, int lineNo, string? beforeUnit, decimal beforeConversion, string baseUnit, int productId,
        IReadOnlyList<ProductUnit> extraUnits, Dictionary<int, string> units)
    {
        var chosen = string.IsNullOrWhiteSpace(unitName) ? null : unitName.Trim();
        if (chosen is null || chosen == baseUnit)
        {
            if (conversionInput is { } given && given != 1)
            {
                throw new DomainException($"{lineNo}行目：基準単位の換算数量は1です。");
            }

            return (baseUnit, 1);
        }

        var master = extraUnits.FirstOrDefault(u => u.ProductId == productId && units[u.UnitId] == chosen);
        if (master is null)
        {
            // 変更前の明細と同じ単位なら、マスタから外れていても引き継ぐ。
            if (beforeUnit == chosen)
            {
                return (chosen, conversionInput ?? beforeConversion);
            }

            throw new DomainException($"{lineNo}行目：単位「{chosen}」は、この商品に登録されていません。");
        }

        return (chosen, conversionInput ?? master.ConversionQuantity);
    }

    /// <summary>
    /// 発注に使う設定。登録済みの発注は、仕入先を変えない限り発注した時点の設定のまま。
    /// 新しい発注と仕入先を変えた発注は、仕入先の指定、なければ会社の設定から決める。消費税は、伝票ごとに端数処理する。
    /// </summary>
    /// <param name="order">発注（新規は null）。</param>
    /// <param name="supplier">仕入先。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>税と端数処理の設定。</returns>
    private async Task<TradeSettings> SettingsForAsync(PurchaseOrder? order, Supplier? supplier, CancellationToken ct)
    {
        if (order is { Id: > 0 } && order.SupplierId == supplier?.Id)
        {
            return order.Settings;
        }

        var company = await db.CompanyProfiles.AsNoTracking().OrderBy(p => p.Id).FirstOrDefaultAsync(ct);
        return new TradeSettings(
            TaxCalculationUnit.Slip,
            supplier?.TaxRounding ?? company?.TaxRounding ?? TradeSettings.Default.TaxRounding,
            company?.AmountRounding ?? TradeSettings.Default.AmountRounding);
    }

    /// <summary>明細を含めて発注を読み込む。</summary>
    /// <param name="query">発注の問い合わせ。</param>
    /// <param name="id">発注の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>発注。</returns>
    private static async Task<PurchaseOrder> FindAsync(IQueryable<PurchaseOrder> query, int id, CancellationToken ct)
        => await query.Include(o => o.Lines).SingleOrDefaultAsync(o => o.Id == id, ct)
            ?? throw NotFoundException.For<PurchaseOrder>(id);

    /// <summary>行バージョンを確かめて保存する。</summary>
    /// <param name="order">発注。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task SaveWithConcurrencyCheckAsync(PurchaseOrder order, string? rowVersion, CancellationToken ct)
    {
        db.SetOriginalRowVersion(order, rowVersion);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyException("他のユーザーが先に更新しました。画面を開き直してから、もう一度操作してください。", ex);
        }
    }
}
