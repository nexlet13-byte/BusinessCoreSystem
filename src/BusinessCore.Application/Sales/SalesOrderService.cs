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
public sealed class SalesOrderService(
    IAppDbContext db, IDocumentNumberGenerator numbers, TimeProvider timeProvider, ICurrentUser currentUser)
{
    public Task<PagedResult<SalesOrderListItem>> SearchAsync(SalesOrderSearch search, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(search);

        var query =
            from o in db.SalesOrders.AsNoTracking()
            join c in db.Customers on o.CustomerId equals c.Id
            select new { Order = o, Customer = c };

        var orderNumber = MasterLookupService.NormalizeCode(search.OrderNumber);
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
                x.Customer.Name, x.Order.Lines.Sum(l => l.Amount), x.Order.Status, x.Order.DeliveryName))
            .ToPagedResultAsync(search.Page, cancellationToken: ct);
    }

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
                l.TaxCategory, l.Amount, l.ShippedQuantity, l.RemainingQuantity, l.CategoryName, l.LostQuantity)).ToList(),
            totals, order.CreatedBy, BusinessCalendar.ToJapanTime(order.CreatedAt), Convert.ToBase64String(order.RowVersion));
    }

    /// <summary>一覧を開いたときの検索条件。受注日は1ヵ月前から当日まで。</summary>
    public SalesOrderSearch DefaultSearch()
    {
        var today = timeProvider.Today();
        return new SalesOrderSearch(From: today.AddMonths(-1), To: today);
    }

    public async Task<SalesOrderInput> NewInputAsync(CancellationToken ct = default)
        => new() { OrderDate = timeProvider.Today(), StaffEmployeeId = await MyEmployeeIdAsync(ct), Lines = [new SalesOrderLineInput()] };

    /// <summary>ログインユーザーに紐づく社員。紐づけがなければ null。</summary>
    private Task<int?> MyEmployeeIdAsync(CancellationToken ct)
        => db.Employees.Where(e => e.UserName == currentUser.UserName && e.IsActive)
            .Select(e => (int?)e.Id)
            .FirstOrDefaultAsync(ct);

    public async Task<(string OrderNumber, SalesOrderInput Input)> GetForEditAsync(int id, CancellationToken ct = default)
    {
        var order = await FindAsync(db.SalesOrders.AsNoTracking(), id, ct);
        if (!order.CanModify)
        {
            throw new DomainException("出荷が始まった受注や、取消・失注のある受注は変更できません。");
        }

        var categories = await LineCategoriesAsync(ct);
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
            StaffEmployeeId = order.StaffEmployeeId,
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
                    TaxCategory = l.TaxCategory,
                })
                .ToList(),
            RowVersion = Convert.ToBase64String(order.RowVersion),
        });
    }

    public async Task<int> CreateAsync(SalesOrderInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        var order = new SalesOrder();
        await ApplyAsync(order, input, ct);
        order.OrderNumber = await numbers.NextAsync(DocumentType.SalesOrder, ct);

        db.SalesOrders.Add(order);
        await db.SaveChangesAsync(ct);
        return order.Id;
    }

    public async Task UpdateAsync(int id, SalesOrderInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        var order = await FindAsync(db.SalesOrders, id, ct);
        await ApplyAsync(order, input, ct);

        // 明細だけを変えた場合も受注の行バージョンが進むように、受注を更新対象にする。
        db.MarkModified(order);
        await SaveWithConcurrencyCheckAsync(order, input.RowVersion, ct);
    }

    public async Task CancelAsync(int id, string rowVersion, CancellationToken ct = default)
    {
        var order = await FindAsync(db.SalesOrders, id, ct);
        order.Cancel();
        await SaveWithConcurrencyCheckAsync(order, rowVersion, ct);
    }

    /// <summary>受注の入力で選べる区分（コード順）。</summary>
    public async Task<IReadOnlyList<LineCategory>> LineCategoriesAsync(CancellationToken ct = default)
        => await db.LineCategories.AsNoTracking()
            .Where(c => c.SlipKind == SlipKind.SalesOrder && c.IsActive)
            .OrderBy(c => c.Code)
            .ToListAsync(ct);

    /// <summary>明細の受注残を失注にする（<paramref name="restore"/> なら取り消す）。</summary>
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

    /// <summary>区分の指定がなければ通常の明細。</summary>
    private static (LineBehavior Behavior, string Name) CategoryOf(SalesOrderLineInput line, IReadOnlyList<LineCategory> categories)
        => categories.FirstOrDefault(c => c.Id == line.LineCategoryId) is { } category
            ? (category.Behavior, category.Name)
            : (LineBehavior.Normal, "受注");

    /// <summary>入力中の明細から合計を計算する（画面のプレビュー用）。入力が済んでいない行は無視する。</summary>
    public async Task<SalesOrderTotals> PreviewTotalsAsync(SalesOrderInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        var lineCategories = await LineCategoriesAsync(ct);
        var complete = input.Lines
            .Where(l => l is { Quantity: > 0 and <= 999999, UnitPrice: >= 0 and <= 999999999 }
                && (l.ProductId is not null || !CategoryOf(l, lineCategories).Behavior.UsesProduct()))
            .ToList();
        var productIds = complete.Select(l => l.ProductId).OfType<int>().ToList();
        var categories = await db.Products.AsNoTracking()
            .Where(p => productIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.TaxCategory, ct);

        // 変更中の受注は、保存するときと同じように、受注した時点の税区分と設定で計算する。
        var existing = input.OrderId is { } orderId
            ? await db.SalesOrders.AsNoTracking().Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == orderId, ct)
            : null;
        foreach (var line in existing?.Lines.Where(l => l.ProductId is not null) ?? [])
        {
            categories[line.ProductId!.Value] = line.TaxCategory;
        }

        var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == input.CustomerId, ct);
        var settings = await SettingsForAsync(existing, customer, ct);
        var date = input.OrderDate ?? timeProvider.Today();

        var lines = complete
            .Select(l => (Line: l, CategoryOf(l, lineCategories).Behavior))
            .Where(x => !x.Behavior.UsesProduct() || categories.ContainsKey(x.Line.ProductId!.Value))
            .Select(x => new TaxableLine(
                SalesOrderLine.CalculateAmount(x.Line.Quantity!.Value, x.Line.UnitPrice!.Value, settings.AmountRounding, x.Behavior),
                TaxRateTable.Get(x.Behavior.UsesProduct() ? categories[x.Line.ProductId!.Value] : x.Line.TaxCategory, date)));

        return new SalesOrderTotals(SalesTax.Calculate(lines, settings, EnteredTax(input)), settings);
    }


    private async Task ApplyAsync(SalesOrder order, SalesOrderInput input, CancellationToken ct)
    {
        var customerId = input.CustomerId ?? throw new DomainException("得意先を選択してください。");
        var orderDate = input.OrderDate ?? throw new DomainException("受注日を入力してください。");

        var customer = await db.Customers.AsNoTracking().SingleOrDefaultAsync(c => c.Id == customerId, ct);
        if (customer is null || (!customer.IsActive && order.CustomerId != customerId))
        {
            throw new DomainException("選択した得意先は使えません。");
        }

        var productIds = input.Lines.Select(l => l.ProductId ?? 0).Distinct().ToList();
        var products = await db.Products.AsNoTracking()
            .Where(p => productIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, ct);

            var unitIds = products.Values.Select(p => p.UnitId).ToList();
            var units = await db.Units.AsNoTracking().Where(u => unitIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);

        var lineCategories = await LineCategoriesAsync(ct);
        var specs = input.Lines.Select((line, index) =>
        {
            var (behavior, categoryName) = CategoryOf(line, lineCategories);
            if (!behavior.UsesProduct())
            {
                var name = string.IsNullOrWhiteSpace(line.ProductName) ? null : line.ProductName.Trim();
                if (name is null && behavior == LineBehavior.Misc)
                {
                    throw new DomainException($"{index + 1}行目：品名を入力してください。");
                }

                return new SalesOrderLineSpec(
                    null, name ?? categoryName, string.IsNullOrWhiteSpace(line.Unit) ? "式" : line.Unit.Trim(),
                    line.Quantity ?? 0, line.UnitPrice ?? -1, line.TaxCategory, behavior, categoryName);
            }

            if (line.ProductId is null)
            {
                throw new DomainException($"{index + 1}行目：商品を選択してください。");
            }

            // すでに受注にある商品は、受注した時点の商品名・単位・税区分を引き継ぐ。
            var existing = order.Lines.FirstOrDefault(l => l.ProductId == line.ProductId);
            var product = products.GetValueOrDefault(line.ProductId.Value);
            if (existing is null && product is not { IsActive: true })
            {
                throw new DomainException($"{index + 1}行目：選択した商品は使えません。");
            }

            return new SalesOrderLineSpec(
                line.ProductId,
                existing?.ProductName ?? product!.Name,
                existing?.Unit ?? units[product!.UnitId],
                line.Quantity ?? 0,
                line.UnitPrice ?? -1,
                existing?.TaxCategory ?? product!.TaxCategory,
                behavior, categoryName);
        }).ToList();

        // 担当者を指定しない場合は、操作しているユーザーの社員にする（紐づけがなければ未設定）。
        var staffId = input.StaffEmployeeId ?? await MyEmployeeIdAsync(ct);
        var staff = await db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == staffId, ct);
        if (staffId is not null && (staff is null || (!staff.IsActive && order.StaffEmployeeId != staffId)))
        {
            throw new DomainException("選択した担当者は使えません。");
        }

        var settings = await SettingsForAsync(order, customer, ct);
        order.SetContents(customerId, orderDate, input.RequestedDeliveryDate, input.Note, specs, settings);
        order.SetTaxAdjustments(EnteredTax(input));
        order.AssignStaff(staff?.Id, staff?.DepartmentId);
        order.SetDelivery(await ResolveDeliveryAsync(order, customerId, input, ct));
    }

    /// <summary>
    /// 納入先を決める。マスタを選んだ場合も、画面で直した名称や住所を優先する。
    /// マスタを選ばず名称だけ入力した場合は直送先。どちらもなければ得意先に納める。
    /// </summary>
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
    private async Task<TradeSettings> SettingsForAsync(SalesOrder? order, Customer? customer, CancellationToken ct)
        => order is { Id: > 0 } && order.CustomerId == customer?.Id
            ? order.Settings
            : await ResolveSettingsAsync(customer, ct);

    /// <summary>得意先に請求先があれば、請求先の設定で税と端数を計算する。</summary>
    private async Task<TradeSettings> ResolveSettingsAsync(Customer? customer, CancellationToken ct)
    {
        var company = await db.CompanyProfiles.AsNoTracking().OrderBy(p => p.Id).FirstOrDefaultAsync(ct);
        var billing = customer?.BillingCustomerId is { } billingId
            ? await db.Customers.AsNoTracking().SingleAsync(c => c.Id == billingId, ct)
            : customer;
        return TradeSettings.Resolve(company, billing);
    }

    private static Dictionary<TaxCategory, decimal> EnteredTax(SalesOrderInput input)
        => input.TaxAdjustments
            .Where(a => a.TaxAmount.HasValue)
            .GroupBy(a => a.TaxCategory)
            .ToDictionary(g => g.Key, g => g.Last().TaxAmount!.Value);

    private static async Task<SalesOrder> FindAsync(IQueryable<SalesOrder> query, int id, CancellationToken ct)
        => await query.Include(o => o.Lines).Include(o => o.TaxAdjustments).SingleOrDefaultAsync(o => o.Id == id, ct)
            ?? throw NotFoundException.For<SalesOrder>(id);

    private async Task SaveWithConcurrencyCheckAsync(SalesOrder order, string? rowVersion, CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(rowVersion))
        {
            db.SetOriginalRowVersion(order, Convert.FromBase64String(rowVersion));
        }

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
