using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Sales;

/// <summary>受注の登録・変更・取消・照会。</summary>
public sealed class SalesOrderService(
    IAppDbContext db, IDocumentNumberGenerator numbers, TimeProvider timeProvider, ICurrentUser currentUser, IUserDirectory users)
{
    public Task<PagedResult<SalesOrderListItem>> SearchAsync(SalesOrderSearch search, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(search);

        var query =
            from o in db.SalesOrders.AsNoTracking()
            join c in db.Customers on o.CustomerId equals c.Id
            select new { Order = o, Customer = c };

        if (!string.IsNullOrWhiteSpace(search.Keyword))
        {
            var k = search.Keyword.Trim();
            query = query.Where(x => x.Order.OrderNumber.Contains(k) || x.Customer.Code.Contains(k) || x.Customer.Name.Contains(k));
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
            .OrderByDescending(x => x.Order.OrderDate).ThenByDescending(x => x.Order.Id)
            .Select(x => new SalesOrderListItem(
                x.Order.Id, x.Order.OrderNumber, x.Order.OrderDate, x.Order.RequestedDeliveryDate,
                x.Customer.Name, x.Order.Lines.Sum(l => l.Amount), x.Order.Status))
            .ToPagedResultAsync(search.Page, cancellationToken: ct);
    }

    public async Task<SalesOrderDetail> GetDetailAsync(int id, CancellationToken ct = default)
    {
        var order = await FindAsync(db.SalesOrders.AsNoTracking(), id, ct);
        var customer = await db.Customers.AsNoTracking().SingleAsync(c => c.Id == order.CustomerId, ct);

        var productIds = order.Lines.Select(l => l.ProductId).ToList();
        var codes = await db.Products.AsNoTracking()
            .Where(p => productIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.Code, ct);

        var lines = order.Lines.OrderBy(l => l.LineNo).ToList();
        var settings = await ResolveSettingsAsync(customer, ct);
        var totals = new SalesOrderTotals(order.CalculateTax(settings), settings);

        var staffName = (await users.ListAsync(ct)).FirstOrDefault(u => u.UserName == order.StaffUserName)?.DisplayName;

        return new SalesOrderDetail(
            order.Id, order.OrderNumber, order.OrderDate, order.RequestedDeliveryDate,
            customer.Code, customer.Name, staffName ?? order.StaffUserName, order.Note, order.Status, order.CanModify,
            lines.Select(l => new SalesOrderLineDetail(
                l.LineNo, codes[l.ProductId], l.ProductName, l.Unit, l.Quantity, l.UnitPrice,
                l.TaxCategory, l.Amount, l.ShippedQuantity, l.RemainingQuantity)).ToList(),
            totals, order.CreatedBy, BusinessCalendar.ToJapanTime(order.CreatedAt), Convert.ToBase64String(order.RowVersion));
    }

    public SalesOrderInput NewInput()
        => new() { OrderDate = timeProvider.Today(), StaffUserName = currentUser.UserName, Lines = [new SalesOrderLineInput()] };

    public Task<IReadOnlyList<UserOption>> StaffOptionsAsync(CancellationToken ct = default) => users.ListAsync(ct);

    public async Task<(string OrderNumber, SalesOrderInput Input)> GetForEditAsync(int id, CancellationToken ct = default)
    {
        var order = await FindAsync(db.SalesOrders.AsNoTracking(), id, ct);
        if (!order.CanModify)
        {
            throw new DomainException("出荷が始まった受注や取り消した受注は変更できません。");
        }

        return (order.OrderNumber, new SalesOrderInput
        {
            CustomerId = order.CustomerId,
            OrderDate = order.OrderDate,
            RequestedDeliveryDate = order.RequestedDeliveryDate,
            Note = order.Note,
            StaffUserName = order.StaffUserName,
            TaxAdjustments = order.TaxAdjustments
                .Select(a => new TaxAdjustmentInput { TaxCategory = a.TaxCategory, TaxAmount = a.TaxAmount })
                .ToList(),
            Lines = order.Lines.OrderBy(l => l.LineNo)
                .Select(l => new SalesOrderLineInput { ProductId = l.ProductId, Quantity = l.Quantity, UnitPrice = l.UnitPrice })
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

    /// <summary>入力中の明細から合計を計算する（画面のプレビュー用）。入力が済んでいない行は無視する。</summary>
    public async Task<SalesOrderTotals> PreviewTotalsAsync(SalesOrderInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        var complete = input.Lines
            .Where(l => l is { ProductId: not null, Quantity: > 0 and <= 999999, UnitPrice: >= 0 and <= 999999999 })
            .ToList();
        var productIds = complete.Select(l => l.ProductId!.Value).ToList();
        var categories = await db.Products.AsNoTracking()
            .Where(p => productIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.TaxCategory, ct);

        var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == input.CustomerId, ct);
        var settings = await ResolveSettingsAsync(customer, ct);
        var date = input.OrderDate ?? timeProvider.Today();

        var lines = complete
            .Where(l => categories.ContainsKey(l.ProductId!.Value))
            .Select(l => new TaxableLine(
                SalesOrderLine.CalculateAmount(l.Quantity!.Value, l.UnitPrice!.Value, settings.AmountRounding),
                TaxRateTable.Get(categories[l.ProductId!.Value], date)));

        return new SalesOrderTotals(SalesTax.Calculate(lines, settings, EnteredTax(input)), settings);
    }

    /// <summary>受注で選べる得意先。変更のときは、無効になっていても現在の得意先は含める。</summary>
    public async Task<IReadOnlyList<CustomerOption>> CustomerOptionsAsync(int? currentId, CancellationToken ct = default)
        => await db.Customers.AsNoTracking()
            .Where(c => c.IsActive || c.Id == currentId)
            .OrderBy(c => c.Code)
            .Select(c => new CustomerOption(c.Id, c.Code, c.Name))
            .ToListAsync(ct);

    public async Task<IReadOnlyList<ProductOption>> ProductOptionsAsync(IReadOnlyCollection<int> currentIds, CancellationToken ct = default)
        => await db.Products.AsNoTracking()
            .Where(p => p.IsActive || currentIds.Contains(p.Id))
            .OrderBy(p => p.Code)
            .Select(p => new ProductOption(p.Id, p.Code, p.Name))
            .ToListAsync(ct);

    public async Task<ProductLookup> LookupProductAsync(int productId, CancellationToken ct = default)
    {
        var product = await db.Products.AsNoTracking().SingleOrDefaultAsync(p => p.Id == productId, ct)
            ?? throw NotFoundException.For<Product>(productId);
        var rate = TaxRateTable.Get(product.TaxCategory, timeProvider.Today());
        return new ProductLookup(product.Id, product.Unit, product.UnitPrice, rate.Label);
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

        var specs = input.Lines.Select((line, index) =>
        {
            // すでに受注にある商品は、受注した時点の商品名・単位・税区分を引き継ぐ。
            var existing = order.Lines.FirstOrDefault(l => l.ProductId == line.ProductId);
            var product = products.GetValueOrDefault(line.ProductId ?? 0);
            if (existing is null && product is not { IsActive: true })
            {
                throw new DomainException($"{index + 1}行目：選択した商品は使えません。");
            }

            return new SalesOrderLineSpec(
                line.ProductId!.Value,
                existing?.ProductName ?? product!.Name,
                existing?.Unit ?? product!.Unit,
                line.Quantity ?? 0,
                line.UnitPrice ?? -1,
                existing?.TaxCategory ?? product!.TaxCategory);
        }).ToList();

        // 担当者を指定しない場合は、操作しているユーザーにする。
        var staff = string.IsNullOrWhiteSpace(input.StaffUserName) ? currentUser.UserName : input.StaffUserName;
        if ((await users.ListAsync(ct)).All(u => u.UserName != staff))
        {
            throw new DomainException("選択した担当者は使えません。");
        }

        var settings = await ResolveSettingsAsync(customer, ct);
        order.SetContents(customerId, orderDate, input.RequestedDeliveryDate, input.Note, specs, settings.AmountRounding);
        order.SetTaxAdjustments(EnteredTax(input), settings);
        order.StaffUserName = staff;
    }

    private async Task<TradeSettings> ResolveSettingsAsync(Customer? customer, CancellationToken ct)
    {
        var company = await db.CompanyProfiles.AsNoTracking().OrderBy(p => p.Id).FirstOrDefaultAsync(ct);
        return TradeSettings.Resolve(company, customer);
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
