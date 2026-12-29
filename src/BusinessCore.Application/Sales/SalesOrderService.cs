using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Lookup;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Sales;

/// <summary>受注の登録・変更・取消・照会。</summary>
/// <param name="db">データベース。</param>
/// <param name="numbers">伝票番号の採番。</param>
/// <param name="timeProvider">現在時刻の提供元。</param>
/// <param name="currentUser">ログイン中のユーザー。</param>
/// <param name="lineSpecs">明細の組み立て。</param>
/// <param name="submissions">二重登録の防止。</param>
public sealed class SalesOrderService(
    IAppDbContext db, IDocumentNumberGenerator numbers, TimeProvider timeProvider, ICurrentUser currentUser, LineSpecBuilder lineSpecs,
    SubmissionGuard submissions)
{
    /// <summary>受注を検索する。</summary>
    /// <param name="search">検索条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧の1ページ分。</returns>
    public Task<PagedResult<SalesOrderListItem>> SearchAsync(SalesOrderSearch search, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(search);

        var query =
            from o in db.SalesOrders.AsNoTracking()
            join c in db.Customers on o.CustomerId equals c.Id
            select new { Order = o, Customer = c };

        var orderNumber = DocumentNumbers.Upgrade(MasterLookupService.NormalizeCode(search.OrderNumber));
        if (orderNumber.Length > 0)
        {
            query = query.Where(x => x.Order.OrderNumber.Contains(orderNumber));
        }

        var customerCode = MasterLookupService.NormalizeCode(search.CustomerCode);
        if (customerCode.Length > 0)
        {
            query = query.Where(x => x.Customer.Code == customerCode);
        }

        if (!string.IsNullOrWhiteSpace(search.DeliveryName))
        {
            var delivery = search.DeliveryName.Trim();
            query = query.Where(x => x.Order.DeliveryName != null && x.Order.DeliveryName.Contains(delivery));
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
            .Select(x => new SalesOrderListItem(
                x.Order.Id, x.Order.OrderNumber, x.Order.OrderDate, x.Order.RequestedDeliveryDate,
                x.Customer.Name, x.Order.Lines.Sum(l => l.NetAmount), x.Order.Status, x.Order.DeliveryName))
            .ToPagedResultAsync(search.Page, cancellationToken: ct);
    }

    /// <summary>受注の詳細を返す。</summary>
    /// <param name="id">受注の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>詳細。</returns>
    public async Task<SalesOrderDetail> GetDetailAsync(int id, CancellationToken ct = default)
    {
        var order = await FindAsync(db.SalesOrders.AsNoTracking(), id, ct);
        var customer = await db.Customers.AsNoTracking().SingleAsync(c => c.Id == order.CustomerId, ct);

        var productIds = order.Lines.Select(l => l.ProductId).OfType<int>().ToList();
        var codes = await db.Products.AsNoTracking()
            .Where(p => productIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.Code, ct);

        var lines = order.Lines.OrderBy(l => l.LineNo).ToList();
        var totals = new SalesOrderTotals(order.CalculateTax(), order.Settings);

        var staffName = await db.Employees.Where(e => e.Id == order.StaffEmployeeId).Select(e => e.Name).FirstOrDefaultAsync(ct);
        var departmentName = await db.Departments.Where(d => d.Id == order.DepartmentId).Select(d => d.Name).FirstOrDefaultAsync(ct);
        var warehouseName = await db.Warehouses.Where(w => w.Id == order.WarehouseId).Select(w => w.Name).FirstOrDefaultAsync(ct);

        return new SalesOrderDetail(
            order.Id, order.OrderNumber, order.OrderDate, order.RequestedDeliveryDate,
            customer.Code, customer.Name, staffName, departmentName, order.Note, order.Status, order.CanModify,
            await db.Customers.Where(c => c.Id == customer.BillingCustomerId).Select(c => c.Name).FirstOrDefaultAsync(ct),
            order.DeliveryName is null
                ? null
                : new DeliveryInfo(order.DeliveryDestinationId, order.DeliveryName, order.DeliveryPostalCode,
                    order.DeliveryAddress, order.DeliveryPhone),
            lines.Select(l => new SalesOrderLineDetail(
                l.LineNo, codes.GetValueOrDefault(l.ProductId ?? 0, string.Empty), l.ProductName, l.Unit, l.Quantity, l.UnitPrice,
                l.TaxCategory, l.Amount, l.ShippedQuantity, l.RemainingQuantity, l.CategoryName, l.LostQuantity,
                l.BaseUnit, l.ConversionQuantity, l.IsTaxInclusive)).ToList(),
            totals, order.CreatedBy, BusinessCalendar.ToJapanTime(order.CreatedAt), Convert.ToBase64String(order.RowVersion))
        {
            IsExportTrade = order.IsExportTrade,
            WarehouseName = warehouseName,
        };
    }

    /// <summary>一覧を開いたときの検索条件。受注日は1ヵ月前から当日まで。</summary>
    /// <returns> 検索条件。</returns>
    public SalesOrderSearch DefaultSearch()
    {
        var today = timeProvider.Today();
        return new SalesOrderSearch(From: today.AddMonths(-1), To: today);
    }

    /// <summary>新規登録の画面の初期値を作る。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>入力内容。</returns>
    public async Task<SalesOrderInput> NewInputAsync(CancellationToken ct = default)
        => new() { OrderDate = timeProvider.Today(), StaffEmployeeId = await MyEmployeeIdAsync(ct), Lines = [new SalesOrderLineInput()] };

    /// <summary>ログインユーザーに紐づく社員。紐づけがなければ null。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>社員の Id（紐づけがなければ null）。</returns>
    private Task<int?> MyEmployeeIdAsync(CancellationToken ct)
        => db.Employees.Where(e => e.UserName == currentUser.UserName && e.IsActive)
            .Select(e => (int?)e.Id)
            .FirstOrDefaultAsync(ct);

    /// <summary>変更の画面の入力内容を返す。</summary>
    /// <param name="id">受注の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>受注番号と入力内容。</returns>
    public async Task<(string OrderNumber, SalesOrderInput Input)> GetForEditAsync(int id, CancellationToken ct = default)
    {
        var order = await FindAsync(db.SalesOrders.AsNoTracking(), id, ct);
        if (!order.CanModify)
        {
            throw new DomainException("出荷が始まった受注や、取消・失注のある受注は変更できません。");
        }

        var categories = await lineSpecs.CategoriesForAsync(SlipKind.SalesOrder, order.Lines, ct);
        int? CategoryIdOf(SalesOrderLine l)
            => (categories.FirstOrDefault(c => c.Behavior == l.Behavior && c.Name == l.CategoryName)
                ?? categories.FirstOrDefault(c => c.Behavior == l.Behavior))?.Id;

        return (order.OrderNumber, new SalesOrderInput
        {
            CustomerId = order.CustomerId,
            OrderDate = order.OrderDate,
            RequestedDeliveryDate = order.RequestedDeliveryDate,
            Note = order.Note,
            OrderId = order.Id,
            IsExportTrade = order.IsExportTrade,
            StaffEmployeeId = order.StaffEmployeeId,
            WarehouseId = order.WarehouseId,
            DeliveryDestinationId = order.DeliveryDestinationId,
            DeliveryName = order.DeliveryName,
            DeliveryPostalCode = order.DeliveryPostalCode,
            DeliveryAddress = order.DeliveryAddress,
            DeliveryPhone = order.DeliveryPhone,
            TaxAdjustments = order.TaxAdjustments
                .Select(a => new TaxAdjustmentInput { TaxCategory = a.TaxCategory, TaxAmount = a.TaxAmount })
                .ToList(),
            Lines = order.Lines.OrderBy(l => l.LineNo)
                .Select(l => new SalesOrderLineInput
                {
                    LineCategoryId = CategoryIdOf(l), ProductId = l.ProductId, Quantity = l.Quantity, UnitPrice = l.UnitPrice,
                    ProductName = l.ProductId is null ? l.ProductName : null, Unit = l.ProductId is null ? l.Unit : null,
                    ProductUnit = l.ProductId is null ? null : l.Unit, ConversionQuantity = l.ProductId is null ? null : l.ConversionQuantity,
                    TaxCategory = l.TaxCategory, Amount = l.IsAmountOverridden ? Math.Abs(l.Amount) : null,
                    IsTaxInclusive = l.IsTaxInclusive,
                })
                .ToList(),
            RowVersion = Convert.ToBase64String(order.RowVersion),
        });
    }

    /// <summary>受注を登録する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>受注の Id。</returns>
    public async Task<int> CreateAsync(SalesOrderInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        // 同じ送信番号で登録済みなら、二重に登録せず、登録済みの受注を返す。
        if (await submissions.FindAsync(input.SubmissionToken, SubmissionKind.SalesOrder, ct) is { } existing)
        {
            return existing;
        }

        var order = new SalesOrder();
        await ApplyAsync(order, input, ct);
        order.OrderNumber = await numbers.NextAsync(DocumentType.SalesOrder, ct);

        db.SalesOrders.Add(order);
        submissions.Record(input.SubmissionToken, SubmissionKind.SalesOrder, order.OrderNumber);
        return await submissions.SaveAsync(
            () => db.SaveChangesAsync(ct), input.SubmissionToken, SubmissionKind.SalesOrder, () => order.Id, ct);
    }

    /// <summary>受注を変更する。</summary>
    /// <param name="id">受注の Id。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task UpdateAsync(int id, SalesOrderInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        var order = await FindAsync(db.SalesOrders, id, ct);
        await ApplyAsync(order, input, ct);

        // 明細だけを変えた場合も受注の行バージョンが進むように、受注を更新対象にする。
        db.MarkModified(order);
        await SaveWithConcurrencyCheckAsync(order, input.RowVersion, ct);
    }

    /// <summary>受注を取り消す。</summary>
    /// <param name="id">受注の Id。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task CancelAsync(int id, string rowVersion, CancellationToken ct = default)
    {
        var order = await FindAsync(db.SalesOrders, id, ct);
        order.Cancel();
        await SaveWithConcurrencyCheckAsync(order, rowVersion, ct);
    }

    /// <summary>受注の入力で選べる区分（コード順）。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>区分の一覧。</returns>
    public Task<IReadOnlyList<LineCategory>> LineCategoriesAsync(CancellationToken ct = default)
        => lineSpecs.CategoriesAsync(SlipKind.SalesOrder, ct);

    /// <summary>受注の変更で選べる区分。無効にした区分でも、その受注の明細がすでに使っているものは残す。</summary>
    /// <param name="orderId">受注の Id（新規は null）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>区分の一覧。</returns>
    public async Task<IReadOnlyList<LineCategory>> LineCategoriesAsync(int? orderId, CancellationToken ct = default)
    {
        if (orderId is not { } id)
        {
            return await LineCategoriesAsync(ct);
        }

        var lines = await db.SalesOrders.AsNoTracking().Where(o => o.Id == id).SelectMany(o => o.Lines).ToListAsync(ct);
        return await lineSpecs.CategoriesForAsync(SlipKind.SalesOrder, lines, ct);
    }

    /// <summary>明細の受注残を失注にする（<paramref name="restore"/> なら取り消す）。</summary>
    /// <param name="id">受注の Id。</param>
    /// <param name="lineNo">行番号。</param>
    /// <param name="restore">失注を取り消すなら true。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task SetLostAsync(int id, int lineNo, bool restore, string rowVersion, CancellationToken ct = default)
    {
        var order = await FindAsync(db.SalesOrders, id, ct);
        if (restore)
        {
            order.RestoreLost(lineNo);
        }
        else
        {
            order.MarkLost(lineNo);
        }

        // 明細だけの変更でも受注の行バージョンを進め、同時の出荷と競合しないようにする。
        db.MarkModified(order);
        await SaveWithConcurrencyCheckAsync(order, rowVersion, ct);
    }


    /// <summary>入力中の明細から合計を計算する（画面のプレビュー用）。入力が済んでいない行は無視する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>合計と税額。</returns>
    public async Task<SalesOrderTotals> PreviewTotalsAsync(SalesOrderInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        // 変更中の受注は、保存するときと同じように、受注した時点の税区分と設定で計算する。
        var existing = input.OrderId is { } orderId
            ? await db.SalesOrders.AsNoTracking().Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == orderId, ct)
            : null;
        var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == input.CustomerId, ct);
        var settings = await SettingsForAsync(existing, customer, ct);
        var lines = await lineSpecs.PreviewAsync(
            input.Lines, SlipKind.SalesOrder, existing?.Lines ?? [], settings.AmountRounding,
            input.OrderDate ?? timeProvider.Today(), ExportTradeFor(existing, customer, input.IsExportTrade), ct);

        return new SalesOrderTotals(SalesTax.Calculate(lines, settings, EnteredTax(input)), settings);
    }


    /// <summary>入力内容を確かめて受注に反映する。</summary>
    /// <param name="order">反映先。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task ApplyAsync(SalesOrder order, SalesOrderInput input, CancellationToken ct)
    {
        var customerId = input.CustomerId ?? throw new DomainException("得意先を選択してください。");
        var orderDate = input.OrderDate ?? throw new DomainException("受注日を入力してください。");

        var customer = await db.Customers.AsNoTracking().SingleOrDefaultAsync(c => c.Id == customerId, ct);
        if (customer is null || (!customer.IsActive && order.CustomerId != customerId))
        {
            throw new DomainException("選択した得意先は使えません。");
        }

        var trade = ExportTradeFor(order, customer, input.IsExportTrade);
        var specs = await lineSpecs.BuildAsync(input.Lines, SlipKind.SalesOrder, order.Lines, trade, ct);

        // 担当者を指定しない場合は、操作しているユーザーの社員にする（紐づけがなければ未設定）。
        var staffId = input.StaffEmployeeId ?? await MyEmployeeIdAsync(ct);
        var staff = await db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == staffId, ct);
        if (staffId is not null && (staff is null || (!staff.IsActive && order.StaffEmployeeId != staffId)))
        {
            throw new DomainException("選択した担当者は使えません。");
        }

        var settings = await SettingsForAsync(order, customer, ct);
        order.SetContents(customerId, orderDate, input.RequestedDeliveryDate, input.Note, specs, settings, trade.IsExport);
        order.SetTaxAdjustments(EnteredTax(input));
        order.AssignStaff(staff?.Id, staff?.DepartmentId);
        order.SetWarehouse(await ResolveWarehouseAsync(order, input.WarehouseId, ct));
        order.SetDelivery(await ResolveDeliveryAsync(order, customerId, input, ct));
    }

    /// <summary>出荷元の倉庫を確かめる。使えるのは有効な倉庫（その受注がすでに指定している倉庫は、無効になっていても残せる）。</summary>
    /// <param name="order">受注。</param>
    /// <param name="warehouseId">入力した倉庫の Id（指定なしは null）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>倉庫の Id（指定なしは null）。</returns>
    private async Task<int?> ResolveWarehouseAsync(SalesOrder order, int? warehouseId, CancellationToken ct)
    {
        if (warehouseId is not { } id)
        {
            return null;
        }

        var warehouse = await db.Warehouses.AsNoTracking().SingleOrDefaultAsync(w => w.Id == id, ct);
        return warehouse is null || (!warehouse.IsActive && order.WarehouseId != id)
            ? throw new DomainException("選択した出荷元の倉庫は使えません。")
            : id;
    }

    /// <summary>
    /// 納入先を決める。マスタを選んだ場合も、画面で直した名称や住所を優先する。
    /// マスタを選ばず名称だけ入力した場合は直送先。どちらもなければ得意先に納める。
    /// </summary>
    /// <param name="order">受注。</param>
    /// <param name="customerId">得意先の Id。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>納入先（得意先に納める場合は null）。</returns>
    private async Task<DeliveryInfo?> ResolveDeliveryAsync(
        SalesOrder order, int customerId, SalesOrderInput input, CancellationToken ct)
    {
        static string? Trimmed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        DeliveryDestination? master = null;
        if (input.DeliveryDestinationId is { } destinationId)
        {
            master = await db.DeliveryDestinations.AsNoTracking().FirstOrDefaultAsync(d => d.Id == destinationId, ct);
            if (master is null || master.CustomerId != customerId
                || (!master.IsActive && order.DeliveryDestinationId != destinationId))
            {
                throw new DomainException("選択した納入先は、この得意先では使えません。");
            }
        }

        var name = Trimmed(input.DeliveryName);
        if (name is null)
        {
            if (master is not null)
            {
                return new DeliveryInfo(master.Id, master.Name, master.PostalCode, master.Address, master.Phone);
            }

            if (Trimmed(input.DeliveryAddress) is not null || Trimmed(input.DeliveryPostalCode) is not null
                || Trimmed(input.DeliveryPhone) is not null)
            {
                throw new DomainException("納入先名を入力してください。");
            }

            return null;
        }

        return new DeliveryInfo(
            master?.Id, name, Trimmed(input.DeliveryPostalCode), Trimmed(input.DeliveryAddress), Trimmed(input.DeliveryPhone));
    }

    /// <summary>
    /// 受注に使う設定。登録済みの受注は、得意先を変えない限り受注した時点の設定のまま。
    /// 新しい受注と得意先を変えた受注は、現在のマスタから決める。
    /// </summary>
    /// <param name="order">受注（新規は null）。</param>
    /// <param name="customer">得意先。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>税と端数処理の設定。</returns>
    private async Task<TradeSettings> SettingsForAsync(SalesOrder? order, Customer? customer, CancellationToken ct)
        => order is { Id: > 0 } && order.CustomerId == customer?.Id
            ? order.Settings
            : await ResolveSettingsAsync(customer, ct);

    /// <summary>
    /// 輸出免税の取引かどうか。入力で指定がなければ、登録済みの受注は、得意先を変えない限り保存した値のまま。
    /// 新しい受注と得意先を変えた受注は、得意先の設定から決める。
    /// 登録済みの受注で、得意先か取引の値が保存した値と違うときは、商品の行の税区分を決め直す。
    /// </summary>
    /// <param name="order">受注（新規は null）。</param>
    /// <param name="customer">得意先。</param>
    /// <param name="requested">入力で指定した値（null は指定なし）。</param>
    /// <returns>輸出免税の取引か、と、税区分を決め直すか。</returns>
    private static ExportTrade ExportTradeFor(SalesOrder? order, Customer? customer, bool? requested)
    {
        var saved = order is { Id: > 0 };
        var sameCustomer = saved && order!.CustomerId == customer?.Id;
        var isExport = requested ?? (sameCustomer ? order!.IsExportTrade : customer?.IsExportTrade ?? false);
        return new ExportTrade(isExport, saved && (!sameCustomer || isExport != order!.IsExportTrade));
    }

    /// <summary>得意先に請求先があれば、請求先の設定で税と端数を計算する。</summary>
    /// <param name="customer">得意先。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>税と端数処理の設定。</returns>
    private async Task<TradeSettings> ResolveSettingsAsync(Customer? customer, CancellationToken ct)
    {
        var company = await db.CompanyProfiles.AsNoTracking().OrderBy(p => p.Id).FirstOrDefaultAsync(ct);
        var billing = customer?.BillingCustomerId is { } billingId
            ? await db.Customers.AsNoTracking().SingleAsync(c => c.Id == billingId, ct)
            : customer;
        return TradeSettings.Resolve(company, billing);
    }

    /// <summary>手入力された消費税額を、税区分ごとにまとめる。</summary>
    /// <param name="input">入力内容。</param>
    /// <returns>税区分ごとの消費税額。</returns>
    private static Dictionary<TaxCategory, decimal> EnteredTax(SalesOrderInput input)
        => input.TaxAdjustments
            .Where(a => a.TaxAmount.HasValue)
            .GroupBy(a => a.TaxCategory)
            .ToDictionary(g => g.Key, g => g.Last().TaxAmount!.Value);

    /// <summary>明細と税の調整を含めて受注を読み込む。</summary>
    /// <param name="query">受注の問い合わせ。</param>
    /// <param name="id">受注の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>受注。</returns>
    private static async Task<SalesOrder> FindAsync(IQueryable<SalesOrder> query, int id, CancellationToken ct)
        => await query.Include(o => o.Lines).Include(o => o.TaxAdjustments).SingleOrDefaultAsync(o => o.Id == id, ct)
            ?? throw NotFoundException.For<SalesOrder>(id);

    /// <summary>行バージョンを確かめて保存する。</summary>
    /// <param name="order">受注。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task SaveWithConcurrencyCheckAsync(SalesOrder order, string? rowVersion, CancellationToken ct)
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
