using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Accounting;
using BusinessCore.Application.Common;
using BusinessCore.Application.Lookup;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Inventory;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Purchasing;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Purchasing;

/// <summary>
/// 入荷の登録・取消・照会。検品に合格した数量を、暫定の単価で在庫に入れ、仕訳「商品・仮払消費税／買掛金」を作る（検収基準）。
/// 発注から入荷すると、発注の入荷数量と状態（一部入荷・入荷完了）が変わる。誤りは、取り消して登録し直す。
/// </summary>
/// <param name="db">データベース。</param>
/// <param name="numbers">伝票番号の採番。</param>
/// <param name="ledger">在庫の台帳。</param>
/// <param name="submissions">二重登録の防止。</param>
/// <param name="journals">仕訳の表示。</param>
/// <param name="timeProvider">現在日時。</param>
public sealed class ReceivingService(
    IAppDbContext db, IDocumentNumberGenerator numbers, IInventoryLedger ledger, SubmissionGuard submissions, JournalService journals,
    TimeProvider timeProvider)
{
    /// <summary>一覧の1ページの件数。</summary>
    private const int PageSize = 20;

    /// <summary>画面の入力欄の、数量の上限（合計のプレビューでも同じ上限を使い、桁あふれを防ぐ）。</summary>
    private const decimal MaxQuantity = 999_999m;

    /// <summary>画面の入力欄の、単価の上限。</summary>
    private const decimal MaxUnitPrice = 999_999_999m;

    /// <summary>入荷日の下限。</summary>
    private static readonly DateOnly EarliestDate = new(2000, 1, 1);

    /// <summary>入荷の一覧を、新しい順で返す（取り消したものを含む）。</summary>
    /// <param name="search">検索条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧の1ページ分。</returns>
    public async Task<PagedResult<ReceivingListItem>> SearchAsync(ReceivingSearch search, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(search);

        var query =
            from r in db.Receivings.AsNoTracking()
            join s in db.Suppliers.AsNoTracking() on r.SupplierId equals s.Id
            join w in db.Warehouses.AsNoTracking() on r.WarehouseId equals w.Id
            select new { Receiving = r, Supplier = s, Warehouse = w };

        var number = MasterLookupService.NormalizeCode(search.ReceivingNumber);
        if (number.Length > 0)
        {
            query = query.Where(x => x.Receiving.ReceivingNumber.Contains(number));
        }

        var supplierCode = MasterLookupService.NormalizeCode(search.SupplierCode);
        if (supplierCode.Length > 0)
        {
            query = query.Where(x => x.Supplier.Code == supplierCode);
        }

        if (search.Status is { } status)
        {
            query = query.Where(x => x.Receiving.Status == status);
        }

        if (search.From is { } from)
        {
            query = query.Where(x => x.Receiving.ReceivingDate >= from);
        }

        if (search.To is { } to)
        {
            query = query.Where(x => x.Receiving.ReceivingDate <= to);
        }

        return await query
            .OrderByDescending(x => x.Receiving.ReceivingDate).ThenByDescending(x => x.Receiving.Id)
            .Select(x => new ReceivingListItem(
                x.Receiving.Id, x.Receiving.ReceivingNumber, x.Receiving.ReceivingDate, x.Supplier.Name, x.Warehouse.Code + " " + x.Warehouse.Name,
                x.Receiving.Lines.Sum(l => l.Amount), x.Receiving.Status))
            .ToPagedResultAsync(search.Page, PageSize, ct);
    }

    /// <summary>一覧を開いたときの検索条件。入荷日は1ヵ月前から当日まで。</summary>
    /// <returns>検索条件。</returns>
    public ReceivingSearch DefaultSearch()
    {
        var today = timeProvider.Today();
        return new ReceivingSearch(From: today.AddMonths(-1), To: today);
    }

    /// <summary>入荷の詳細を返す。</summary>
    /// <param name="id">入荷の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>詳細。</returns>
    /// <exception cref="NotFoundException">入荷がないとき。</exception>
    public async Task<ReceivingDetail> GetDetailAsync(int id, CancellationToken ct = default)
    {
        var receiving = await db.Receivings.AsNoTracking()
            .Include(r => r.Lines).Include(r => r.JournalEntry!).ThenInclude(j => j.Lines)
            .Include(r => r.CancelJournalEntry!).ThenInclude(j => j.Lines)
            .SingleOrDefaultAsync(r => r.Id == id, ct)
            ?? throw NotFoundException.For<Receiving>(id);
        var supplier = await db.Suppliers.AsNoTracking().SingleAsync(s => s.Id == receiving.SupplierId, ct);
        var warehouse = await db.Warehouses.AsNoTracking().Where(w => w.Id == receiving.WarehouseId).Select(w => w.Code + " " + w.Name).SingleAsync(ct);
        var productIds = receiving.Lines.Select(l => l.ProductId).ToList();
        var codes = await db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Code, ct);
        var orderLineIds = receiving.Lines.Where(l => l.PurchaseOrderLineId != null).Select(l => l.PurchaseOrderLineId!.Value).ToList();
        var orders = await (from o in db.PurchaseOrders.AsNoTracking()
                            from l in o.Lines
                            where orderLineIds.Contains(l.Id)
                            select new { LineId = l.Id, o.Id, o.OrderNumber }).ToDictionaryAsync(x => x.LineId, ct);

        var entries = new List<JournalEntry> { receiving.JournalEntry! };
        if (receiving.CancelJournalEntry is not null)
        {
            entries.Add(receiving.CancelJournalEntry);
        }

        var views = await journals.ToViewsAsync(entries, ct);
        var invoice = receiving.SupplierInvoiceId is { } invoiceId
            ? await db.SupplierInvoices.AsNoTracking().Where(i => i.Id == invoiceId).Select(i => new { i.Id, i.InvoiceNumber }).SingleAsync(ct)
            : null;
        return new ReceivingDetail(
            receiving.Id, receiving.ReceivingNumber, receiving.ReceivingDate, supplier.Code, supplier.Name, warehouse, receiving.Note, receiving.Status,
            receiving.Lines.OrderBy(l => l.LineNo).Select(l => new ReceivingLineDetail(
                l.LineNo, codes.GetValueOrDefault(l.ProductId, string.Empty), l.ProductName, l.Unit, l.Quantity, l.RejectedQuantity, l.ConversionQuantity,
                l.BaseUnit, l.UnitPrice, l.TaxCategory, l.Amount,
                l.PurchaseOrderLineId is { } lineId && orders.TryGetValue(lineId, out var order) ? order.Id : null,
                l.PurchaseOrderLineId is { } lineId2 && orders.TryGetValue(lineId2, out var order2) ? order2.OrderNumber : null)).ToList(),
            new SalesOrderTotals(receiving.CalculateTax(), receiving.Settings), views[0], views.Count > 1 ? views[1] : null,
            receiving.CreatedBy, BusinessCalendar.ToJapanTime(receiving.CreatedAt), Convert.ToBase64String(receiving.RowVersion),
            invoice is null ? null : (invoice.Id, invoice.InvoiceNumber));
    }

    /// <summary>
    /// 新規登録の画面の初期値を作る。発注を指定すると、その発注の発注残を、発注した単位・単価で入れる（数量は発注残）。
    /// </summary>
    /// <param name="orderId">発注の Id（発注のない入荷は null）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>入力内容。</returns>
    /// <exception cref="NotFoundException">発注がないとき。</exception>
    /// <exception cref="DomainException">発注が入荷できない状態のとき。</exception>
    public async Task<ReceivingInput> NewInputAsync(int? orderId, CancellationToken ct = default)
    {
        var today = timeProvider.Today();
        if (orderId is not { } id)
        {
            return new ReceivingInput
            {
                ReceivingDate = today,
                WarehouseId = (await db.CompanyProfiles.AsNoTracking().OrderBy(p => p.Id).FirstOrDefaultAsync(ct))?.DefaultWarehouseId,
                Lines = [new ReceivingLineInput()],
            };
        }

        var order = await db.PurchaseOrders.AsNoTracking().Include(o => o.Lines).SingleOrDefaultAsync(o => o.Id == id, ct)
            ?? throw NotFoundException.For<PurchaseOrder>(id);
        if (!order.CanReceive)
        {
            throw new DomainException($"発注 {order.OrderNumber} は、入荷できる状態ではありません。");
        }

        return new ReceivingInput
        {
            SupplierId = order.SupplierId,
            WarehouseId = order.WarehouseId,
            ReceivingDate = today,
            Lines = order.Lines.OrderBy(l => l.LineNo)
                .Where(l => l.RemainingQuantity > 0)
                .Select(l => new ReceivingLineInput
                {
                    PurchaseOrderLineId = l.Id,
                    ProductId = l.ProductId,
                    // 発注残を、発注した単位の数量にする。小数第2位で割り切れないとき（ケースの発注をバラで一部入荷したあとなど）は、
                    // 基準単位で入れる（数量は発注残そのまま。単価は基準単位あたりに換算する）。
                    Quantity = IsExactIn2Places(l.RemainingQuantity / l.ConversionQuantity) ? l.RemainingQuantity / l.ConversionQuantity : Math.Floor(l.RemainingQuantity * 100) / 100,
                    RejectedQuantity = 0,
                    ProductUnit = IsExactIn2Places(l.RemainingQuantity / l.ConversionQuantity) ? l.Unit : l.BaseUnit,
                    ConversionQuantity = IsExactIn2Places(l.RemainingQuantity / l.ConversionQuantity) ? l.ConversionQuantity : 1,
                    UnitPrice = IsExactIn2Places(l.RemainingQuantity / l.ConversionQuantity)
                        ? l.UnitPrice
                        : Math.Round(l.UnitPrice / l.ConversionQuantity, ProductUnit.PurchasePriceDecimalPlaces, MidpointRounding.AwayFromZero),
                })
                .Where(l => l.Quantity > 0)
                .ToList(),
        };
    }

    /// <summary>数量が、小数第2位までで表せるか。</summary>
    /// <param name="quantity">数量。</param>
    /// <returns>表せるとき true。</returns>
    private static bool IsExactIn2Places(decimal quantity) => decimal.Round(quantity, 2) == quantity;

    /// <summary>入荷の明細に出す、元の発注の「発注番号 行番号」を返す。</summary>
    /// <param name="orderLineIds">発注明細の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>発注明細の Id ごとの表示。</returns>
    public async Task<IReadOnlyDictionary<int, string>> OrderLineLabelsAsync(IReadOnlyCollection<int> orderLineIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(orderLineIds);
        var rows = await (from o in db.PurchaseOrders.AsNoTracking()
                          from l in o.Lines
                          where orderLineIds.Contains(l.Id)
                          select new { l.Id, o.OrderNumber, l.LineNo }).ToListAsync(ct);
        return rows.ToDictionary(r => r.Id, r => $"{r.OrderNumber}-{r.LineNo}");
    }

    /// <summary>
    /// 入荷を登録する。同じ送信番号の2回目は、登録せずに登録済みの Id を返す。
    /// 合格した数量を在庫に入れ、仕訳を作り、発注から入荷したときは発注の入荷数量と状態を直す。
    /// </summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>入荷の Id。</returns>
    /// <exception cref="DomainException">仕入先・倉庫・商品・数量・単価・入荷日が正しくないとき、発注残を超えるとき。</exception>
    public async Task<int> CreateAsync(ReceivingInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (await submissions.FindAsync(input.SubmissionToken, SubmissionKind.Receiving, ct) is { } existing)
        {
            return existing;
        }

        var supplierId = input.SupplierId ?? throw new DomainException("仕入先を選択してください。");
        var warehouseId = input.WarehouseId ?? throw new DomainException("入荷先の倉庫を選択してください。");
        var date = input.ReceivingDate ?? throw new DomainException("入荷日を入力してください。");
        if (date < EarliestDate || date > timeProvider.Today())
        {
            throw new DomainException("入荷日には、2000年1月1日から今日までの日付を入力してください。");
        }

        // 発注から入荷する（すべての行が発注の明細）ときは、発注のあとで無効にした仕入先・倉庫でも、発注残を入荷できる。
        var allFromOrders = input.Lines.Count > 0 && input.Lines.All(l => l.PurchaseOrderLineId != null);
        var supplier = await db.Suppliers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == supplierId, ct);
        if (supplier is null || (!supplier.IsActive && !allFromOrders))
        {
            throw new DomainException("選択した仕入先は使えません。");
        }

        var warehouse = await db.Warehouses.AsNoTracking().FirstOrDefaultAsync(w => w.Id == warehouseId, ct);
        if (warehouse is null || (!warehouse.IsActive && !allFromOrders))
        {
            throw new DomainException("選択した倉庫は使えません。");
        }

        var settings = await SettingsForAsync(supplier, ct);
        var accounts = await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Code, a => a.Id, ct);
        var receivingNumber = await numbers.NextAsync(DocumentType.Receiving, ct);
        var journalNumber = await numbers.NextAsync(DocumentType.Journal, ct);
        Receiving? saved = null;

        // 同時に同じ送信番号が来たときに、登録済みの入荷を返せるように、排他エラーの変換は SaveAsync の中で行う。
        return await submissions.SaveAsync(
            async () =>
            {
                try
                {
                    await db.ExecuteInTransactionAsync(
                    async token =>
                    {
                        var (specs, orders) = await BuildLinesAsync(supplierId, warehouseId, input.Lines, token);
                        var receiving = Receiving.Register(
                            receivingNumber, supplierId, warehouseId, date, input.Note, specs, settings,
                            r => JournalEntry.Create(
                                JournalSourceType.Receiving, journalNumber, date, $"入荷 {r.ReceivingNumber}（{supplier.Name}）", JournalLines(r, accounts, supplierId)));

                        // 発注から入荷した分を、発注の入荷数量に足す（発注残を超えるときは断る）。
                        foreach (var (order, quantities) in ReceivedByOrder(receiving, orders))
                        {
                            order.RecordReceipts(quantities);
                            db.MarkModified(order);
                        }

                        // 在庫の行は、商品の昇順で更新する（同時に登録・払出しても、行をロックする順番がそろう）。
                        foreach (var line in receiving.Lines.Where(l => l.BaseAcceptedQuantity > 0).OrderBy(l => l.ProductId))
                        {
                            await ledger.ReceiveAsync(
                                new InventoryMovementRequest(InventoryMovementKind.Receiving, date, line.ProductId, warehouseId, receivingNumber, line.LineNo),
                                line.BaseAcceptedQuantity, line.Amount, token);
                        }

                        db.Receivings.Add(receiving);
                        submissions.Record(input.SubmissionToken, SubmissionKind.Receiving, receivingNumber);
                        await db.SaveChangesAsync(token);
                        saved = receiving;
                        return 0;
                    },
                    async token => await db.JournalEntries.AnyAsync(j => j.EntryNumber == journalNumber, token),
                    ct);
                }
                catch (DbUpdateConcurrencyException ex)
                {
                    throw new ConcurrencyException("同じ発注への入荷が、同時に登録されました。画面を開き直してから、もう一度登録してください。", ex);
                }
            },
            input.SubmissionToken, SubmissionKind.Receiving, () => saved!.Id, ct);
    }

    /// <summary>入荷を取り消す。入れた数量と評価額を在庫から引き、発注の入荷数量を戻し、仕訳の赤仕訳を作る。</summary>
    /// <param name="id">入荷の Id。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    /// <exception cref="DomainException">取消済み、または在庫が足りなくて戻せないとき。</exception>
    public async Task CancelAsync(int id, string rowVersion, CancellationToken ct = default)
    {
        var current = await db.Receivings.AsNoTracking().Where(r => r.Id == id).Select(r => r.Status).SingleOrDefaultAsync(ct);
        if (current == default)
        {
            throw NotFoundException.For<Receiving>(id);
        }

        if (current != ReceivingStatus.Received)
        {
            // 仕訳番号を使う前に確かめる（欠番を作らない）。
            throw new DomainException("この入荷は取り消し済みです。");
        }

        var journalNumber = await numbers.NextAsync(DocumentType.Journal, ct);
        try
        {
            await db.ExecuteInTransactionAsync(
                async token =>
                {
                    var receiving = await db.Receivings
                        .Include(r => r.Lines).Include(r => r.JournalEntry!).ThenInclude(j => j.Lines)
                        .SingleAsync(r => r.Id == id, token);
                    receiving.Cancel(j => j.Reverse(journalNumber, receiving.ReceivingDate, $"入荷の取消（元 {j.EntryNumber}）"));
                    db.SetOriginalRowVersion(receiving, rowVersion);

                    var lineIds = receiving.Lines.Where(l => l.PurchaseOrderLineId != null).Select(l => l.PurchaseOrderLineId!.Value).ToList();
                    var orders = await db.PurchaseOrders.Include(o => o.Lines).Where(o => o.Lines.Any(l => lineIds.Contains(l.Id))).OrderBy(o => o.Id).ToListAsync(token);
                    foreach (var (order, quantities) in ReceivedByOrder(receiving, orders))
                    {
                        order.RevertReceipts(quantities);
                        db.MarkModified(order);
                    }

                    foreach (var line in receiving.Lines.Where(l => l.BaseAcceptedQuantity > 0).OrderBy(l => l.ProductId))
                    {
                        await ledger.RemoveAsync(
                            new InventoryMovementRequest(InventoryMovementKind.ReceivingCancel, receiving.ReceivingDate, line.ProductId, receiving.WarehouseId, receiving.ReceivingNumber, line.LineNo),
                            line.BaseAcceptedQuantity, line.Amount, token);
                    }

                    await db.SaveChangesAsync(token);
                    return 0;
                },
                async token => await db.JournalEntries.AnyAsync(j => j.EntryNumber == journalNumber, token),
                ct);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyException("他のユーザーが先に更新しました。画面を開き直してから、もう一度操作してください。", ex);
        }
        catch (DomainException)
        {
            // 同時に取り消した相手が先に在庫を戻したときは、在庫が足りないのではなく、取り消し済み。
            if (await db.Receivings.AsNoTracking().AnyAsync(r => r.Id == id && r.Status == ReceivingStatus.Cancelled, ct))
            {
                throw new DomainException("この入荷は取り消し済みです。");
            }

            throw;
        }
    }

    /// <summary>入力中の明細から合計を計算する（画面のプレビュー用）。入力が済んでいない行は無視する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>合計と税額。</returns>
    public async Task<SalesOrderTotals> PreviewTotalsAsync(ReceivingInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        var supplier = await db.Suppliers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == input.SupplierId, ct);
        var settings = await SettingsForAsync(supplier, ct);
        var date = input.ReceivingDate ?? timeProvider.Today();

        // 発注の明細から入荷する行は、発注時点の税区分で計算する（登録されるのと同じ）。
        var productIds = input.Lines.Select(l => l.ProductId).OfType<int>().Distinct().ToList();
        var categories = await db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.TaxCategory, ct);
        var orderLineIds = input.Lines.Where(l => l.PurchaseOrderLineId != null).Select(l => l.PurchaseOrderLineId!.Value).ToList();
        var orderCategories = await (from o in db.PurchaseOrders.AsNoTracking()
                                     from l in o.Lines
                                     where orderLineIds.Contains(l.Id)
                                     select new { l.Id, l.TaxCategory }).ToDictionaryAsync(x => x.Id, x => x.TaxCategory, ct);
        var lines = new List<TaxableLine>();
        foreach (var l in input.Lines)
        {
            var rejected = l.RejectedQuantity ?? 0;
            if (l is not { ProductId: { } productId, Quantity: > 0 and <= MaxQuantity, UnitPrice: >= 0 and <= MaxUnitPrice }
                || rejected < 0 || rejected > l.Quantity || !categories.TryGetValue(productId, out var category))
            {
                continue;
            }

            if (l.PurchaseOrderLineId is { } lineId && orderCategories.TryGetValue(lineId, out var orderCategory))
            {
                category = orderCategory;
            }

            try
            {
                lines.Add(new TaxableLine(
                    Rounding.ToYen((l.Quantity!.Value - rejected) * l.UnitPrice!.Value, settings.AmountRounding), TaxRateTable.Get(category, date)));
            }
            catch (DomainException)
            {
                // 入荷日に税率がない（制度より前の日付）。プレビューは出さず、登録のときに、日付のエラーとして知らせる。
                return new SalesOrderTotals(SalesTax.Calculate([], settings), settings);
            }
        }

        return new SalesOrderTotals(SalesTax.Calculate(lines, settings), settings);
    }

    /// <summary>入力した明細を、保存する内容にする。商品・単位・発注との対応をマスタと発注で確かめる。</summary>
    /// <param name="supplierId">仕入先の Id。</param>
    /// <param name="warehouseId">入荷先の倉庫の Id。</param>
    /// <param name="input">入力した明細。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>明細の内容と、対応する発注（発注の Id の昇順。追跡して読み込む）。</returns>
    private async Task<(List<ReceivingLineSpec> Specs, List<PurchaseOrder> Orders)> BuildLinesAsync(
        int supplierId, int warehouseId, List<ReceivingLineInput> input, CancellationToken ct)
    {
        var orderLineIds = input.Where(l => l.PurchaseOrderLineId != null).Select(l => l.PurchaseOrderLineId!.Value).Distinct().ToList();
        var orders = await db.PurchaseOrders.Include(o => o.Lines).Where(o => o.Lines.Any(l => orderLineIds.Contains(l.Id))).OrderBy(o => o.Id).ToListAsync(ct);
        var orderLines = orders.SelectMany(o => o.Lines.Select(l => (Order: o, Line: l))).ToDictionary(x => x.Line.Id);

        var productIds = input.Select(l => l.ProductId).OfType<int>().Concat(orderLines.Values.Select(x => x.Line.ProductId)).Distinct().ToList();
        var products = await db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var extraUnits = await db.ProductUnits.AsNoTracking().Where(u => productIds.Contains(u.ProductId)).ToListAsync(ct);
        var unitIds = products.Values.Select(p => p.UnitId).Concat(extraUnits.Select(u => u.UnitId)).Distinct().ToList();
        var units = await db.Units.AsNoTracking().Where(u => unitIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);

        var specs = new List<ReceivingLineSpec>();
        for (var i = 0; i < input.Count; i++)
        {
            var line = input[i];
            var lineNo = i + 1;
            PurchaseOrderLine? orderLine = null;
            if (line.PurchaseOrderLineId is { } orderLineId)
            {
                if (!orderLines.TryGetValue(orderLineId, out var found))
                {
                    throw new DomainException($"{lineNo}行目：元の発注の明細が見つかりません。");
                }

                if (found.Order.SupplierId != supplierId)
                {
                    throw new DomainException($"{lineNo}行目：発注 {found.Order.OrderNumber} は、別の仕入先への発注です。");
                }

                if (found.Order.WarehouseId != warehouseId)
                {
                    throw new DomainException($"{lineNo}行目：発注 {found.Order.OrderNumber} の入荷先の倉庫と、入荷先の倉庫が違います。");
                }

                orderLine = found.Line;
            }

            var productId = orderLine?.ProductId ?? line.ProductId;
            if (productId is null || !products.TryGetValue(productId.Value, out var product))
            {
                throw new DomainException($"{lineNo}行目：商品を選択してください。");
            }

            if (orderLine is not null && line.ProductId is { } chosen && chosen != orderLine.ProductId)
            {
                throw new DomainException($"{lineNo}行目：発注の明細と、商品が違います。");
            }

            // 発注から入荷する行は、今は使えない商品でも入荷できる（発注の時点で選んだ商品）。発注のない入荷は、有効な商品だけ。
            if (orderLine is null && !product.IsActive)
            {
                throw new DomainException($"{lineNo}行目：選択した商品は使えません。");
            }

            if (orderLine is null && product.InventoryControl == InventoryControl.None)
            {
                throw new DomainException($"{lineNo}行目：在庫を管理しない商品は入荷できません。経費などは、仕入先の請求書（仕入）で入力します。");
            }

            var baseUnit = orderLine?.BaseUnit is { Length: > 0 } ? orderLine.BaseUnit : units[product.UnitId];
            var (unit, conversion) = PurchaseOrderService.ChooseUnit(
                line.ProductUnit, line.ConversionQuantity, lineNo, orderLine?.Unit, orderLine?.ConversionQuantity ?? 1, baseUnit, product.Id, extraUnits, units);
            specs.Add(new ReceivingLineSpec(
                line.PurchaseOrderLineId, product.Id, orderLine?.ProductName ?? product.Name, unit, baseUnit, conversion, line.Quantity ?? 0,
                line.RejectedQuantity ?? 0, line.UnitPrice ?? -1, orderLine?.TaxCategory ?? product.TaxCategory));
        }

        return (specs, orders);
    }

    /// <summary>入荷の明細を、発注ごとの「発注明細の Id → 合格した数量（基準単位）」にまとめる。</summary>
    /// <param name="receiving">入荷。</param>
    /// <param name="orders">対応する発注。</param>
    /// <returns>発注ごとの入荷数量（発注の Id の昇順）。</returns>
    private static IEnumerable<(PurchaseOrder Order, Dictionary<int, decimal> Quantities)> ReceivedByOrder(Receiving receiving, List<PurchaseOrder> orders)
    {
        foreach (var order in orders.OrderBy(o => o.Id))
        {
            var ids = order.Lines.Select(l => l.Id).ToHashSet();
            var quantities = receiving.Lines
                .Where(l => l.PurchaseOrderLineId is { } id && ids.Contains(id) && l.BaseAcceptedQuantity > 0)
                .GroupBy(l => l.PurchaseOrderLineId!.Value)
                .ToDictionary(g => g.Key, g => g.Sum(l => l.BaseAcceptedQuantity));
            yield return (order, quantities);
        }
    }

    /// <summary>入荷の仕訳の明細。借方は商品（税抜）と仮払消費税、貸方は買掛金（税込。補助は仕入先）。</summary>
    /// <param name="receiving">入荷。</param>
    /// <param name="accounts">勘定科目のコードと Id。</param>
    /// <param name="supplierId">仕入先の Id。</param>
    /// <returns>仕訳の明細。</returns>
    private static List<JournalLine> JournalLines(Receiving receiving, Dictionary<string, int> accounts, int supplierId)
    {
        var excluding = receiving.AmountExcludingTax;
        var tax = receiving.CalculateTax().Sum(t => t.TaxAmount);
        var lines = new List<JournalLine> { JournalLine.OfDebit(accounts[SystemAccountCodes.Merchandise], excluding) };
        if (tax > 0)
        {
            lines.Add(JournalLine.OfDebit(accounts[SystemAccountCodes.ProvisionalTaxPaid], tax));
        }

        lines.Add(JournalLine.OfCredit(accounts[SystemAccountCodes.AccountsPayable], excluding + tax, supplierId: supplierId));
        return lines;
    }

    /// <summary>入荷に使う設定。仕入先の指定、なければ会社の設定から決める。消費税は、伝票ごとに端数処理する。</summary>
    /// <param name="supplier">仕入先。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>税と端数処理の設定。</returns>
    private async Task<TradeSettings> SettingsForAsync(Supplier? supplier, CancellationToken ct)
    {
        var company = await db.CompanyProfiles.AsNoTracking().OrderBy(p => p.Id).FirstOrDefaultAsync(ct);
        return new TradeSettings(
            TaxCalculationUnit.Slip,
            supplier?.TaxRounding ?? company?.TaxRounding ?? TradeSettings.Default.TaxRounding,
            company?.AmountRounding ?? TradeSettings.Default.AmountRounding);
    }
}
