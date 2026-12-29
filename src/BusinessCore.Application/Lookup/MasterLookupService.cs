using System.Linq.Expressions;
using System.Text;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Billing;
using BusinessCore.Application.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Lookup;

/// <summary>検索するマスタの種類。</summary>
public enum LookupType
{
    /// <summary>得意先。</summary>
    Customer,
    /// <summary>商品。</summary>
    Product,

    /// <summary>受注番号の検索（一覧の検索条件で使う）。</summary>
    SalesOrder,

    /// <summary>単位。</summary>
    Unit,

    /// <summary>部署。</summary>
    Department,

    /// <summary>社員。</summary>
    Employee,

    /// <summary>納入先。parentId で得意先を絞る。</summary>
    Destination,

    /// <summary>仕入先。</summary>
    Supplier,

    /// <summary>仕入・発注で選ぶ商品（在庫を管理する商品だけ。単価は仕入単価）。</summary>
    PurchaseProduct,
}

/// <summary>無効な得意先を、残っているものがある場合だけ候補にする画面。</summary>
public enum OutstandingFor
{
    /// <summary>絞り込まない（過去の伝票を探す画面など）。</summary>
    None,

    /// <summary>入金の入力：売掛金の残高か、これから売上になる未検収の伝票がある得意先。</summary>
    Receipt,

    /// <summary>請求締め：売掛金の残高か、まだ請求していない伝票・入金がある得意先。</summary>
    Closing,
}

/// <summary>商品に販売できる単位。換算数量は、その単位1つが基準単位いくつか。</summary>
/// <param name="Name">単位名。</param>
/// <param name="ConversionQuantity">換算数量。</param>
/// <param name="UnitPrice">単価。</param>
public sealed record UnitOption(string Name, decimal ConversionQuantity, decimal UnitPrice);

/// <summary>検索画面とコード入力で使うマスタの1件。単位・単価・税率は商品のときだけ入る。</summary>
/// <param name="Id">主キー。</param>
/// <param name="Code">コード。</param>
/// <param name="Name">名称。</param>
/// <param name="Unit">基準単位（商品）。</param>
/// <param name="UnitPrice">単価（商品）。</param>
/// <param name="TaxLabel">税率の表示（商品）。</param>
public sealed record LookupItem(int Id, string Code, string Name, string? Unit = null, decimal? UnitPrice = null, string? TaxLabel = null)
{
    /// <summary>納入先の郵便番号・住所・電話番号。</summary>
    public string? PostalCode { get; init; }

    /// <summary>納入先の住所。</summary>
    public string? Address { get; init; }

    /// <summary>納入先の電話番号。</summary>
    public string? Phone { get; init; }

    /// <summary>商品の販売単位。先頭が基準単位（換算数量1）。</summary>
    public IReadOnlyList<UnitOption>? Units { get; init; }

    /// <summary>商品の主要単位の名称（商品）。受注・売上の明細で、最初に選ぶ単位。空なら基準単位。</summary>
    public string? PrimaryUnit { get; init; }

    /// <summary>得意先が輸出免税の取引か（得意先）。伝票の「輸出免税の取引」の初期値になる。</summary>
    public bool? IsExportTrade { get; init; }

    /// <summary>商品の税区分が、消費税額を計算する区分（標準・軽減）か（商品）。輸出免税の取引なら、画面の税の表示を「免税」にする。</summary>
    public bool? IsTaxable { get; init; }

    /// <summary>商品の単価が税込か（商品）。受注・売上の明細の「単価の基準」の初期値になる。</summary>
    public bool? IsTaxInclusive { get; init; }

    /// <summary>商品の税区分の値（商品。<see cref="TaxCategory"/> の数値）。税込単価の商品を輸出免税の行に入れるとき、受注日の税率で税抜に換算するのに使う（税率は日付で変わるので、率ではなく区分を返す）。</summary>
    public int? TaxCategory { get; init; }
}

/// <summary>
/// 虫眼鏡の検索。伝票に新しく選べるのは有効なマスタだけ。
/// 過去の伝票を探す画面では、無効なマスタも対象にする（includeInactive）。
/// </summary>
/// <param name="db">データベース。</param>
/// <param name="timeProvider">現在時刻の提供元。</param>
public sealed class MasterLookupService(IAppDbContext db, TimeProvider timeProvider)
{
    /// <summary>検索画面の1ページの件数。</summary>
    private const int PageSize = 10;

    /// <summary>入力されたコードを、全角英数字や小文字でも一致するようにそろえる。</summary>
    /// <param name="code">入力されたコード。</param>
    /// <returns>そろえたコード。</returns>
    public static string NormalizeCode(string? code)
        => (code ?? string.Empty).Normalize(NormalizationForm.FormKC).Trim().ToUpperInvariant();

    /// <summary>マスタを検索する。</summary>
    /// <param name="type">マスタの種類。</param>
    /// <param name="keyword">検索の文字列。</param>
    /// <param name="page">ページ番号。</param>
    /// <param name="includeInactive">無効なものも含めるか。</param>
    /// <param name="parentId">納入先の場合の得意先の Id。</param>
    /// <param name="outstanding">得意先の場合に、無効な得意先を残っているものがある場合に限る画面。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧の1ページ分。</returns>
    public async Task<PagedResult<LookupItem>> SearchAsync(
        LookupType type, string? keyword, int page, bool includeInactive = false, int? parentId = null,
        OutstandingFor outstanding = OutstandingFor.None, CancellationToken ct = default)
    {
        var k = keyword?.Trim();
        var code = NormalizeCode(keyword);

        if (type == LookupType.Destination)
        {
            var destinations = Destinations(parentId, includeInactive);
            if (!string.IsNullOrEmpty(k))
            {
                destinations = destinations.Where(d => d.Code.Contains(code) || d.Name.Contains(k));
            }

            return await destinations.OrderBy(d => d.CustomerId).ThenBy(d => d.Code)
                .Select(d => new LookupItem(d.Id, d.Code, d.Name, null, null, null)
                {
                    PostalCode = d.PostalCode, Address = d.Address, Phone = d.Phone,
                })
                .ToPagedResultAsync(page, PageSize, ct);
        }

        if (type == LookupType.SalesOrder)
        {
            return await SearchSalesOrdersAsync(k, code, page, ct);
        }

        if (type == LookupType.Unit)
        {
            return await SearchCodeMasterAsync<UnitOfMeasure>(k, code, page, includeInactive, ct);
        }

        if (type == LookupType.Department)
        {
            return await SearchCodeMasterAsync<Department>(k, code, page, includeInactive, ct);
        }

        if (type == LookupType.Supplier)
        {
            var suppliers = db.Suppliers.AsNoTracking().Where(s => includeInactive || s.IsActive);
            if (!string.IsNullOrEmpty(k))
            {
                suppliers = suppliers.Where(s => s.Code.Contains(code) || s.Name.Contains(k) || (s.NameKana != null && s.NameKana.Contains(k)));
            }

            return await suppliers.OrderBy(s => s.Code)
                .Select(s => new LookupItem(s.Id, s.Code, s.Name, null, null, null))
                .ToPagedResultAsync(page, PageSize, ct);
        }

        if (type == LookupType.Employee)
        {
            var employees = db.Employees.AsNoTracking().Where(e => includeInactive || e.IsActive);
            if (!string.IsNullOrEmpty(k))
            {
                employees = employees.Where(e => e.Code.Contains(code) || e.Name.Contains(k) || (e.NameKana != null && e.NameKana.Contains(k)));
            }

            return await employees.OrderBy(e => e.Code)
                .Select(e => new LookupItem(e.Id, e.Code, e.Name, null, null, null))
                .ToPagedResultAsync(page, PageSize, ct);
        }

        if (type == LookupType.Customer)
        {
            var customers = Customers(includeInactive, outstanding);
            if (!string.IsNullOrEmpty(k))
            {
                customers = customers.Where(c => c.Code.Contains(code) || c.Name.Contains(k) || (c.NameKana != null && c.NameKana.Contains(k)));
            }

            return await customers.OrderBy(c => c.Code)
                .Select(c => new LookupItem(c.Id, c.Code, c.Name, null, null, null) { IsExportTrade = c.IsExportTrade })
                .ToPagedResultAsync(page, PageSize, ct);
        }

        var products = db.Products.AsNoTracking().Where(p => includeInactive || p.IsActive);
        if (type == LookupType.PurchaseProduct)
        {
            products = products.Where(p => p.InventoryControl != InventoryControl.None);
        }

        if (!string.IsNullOrEmpty(k))
        {
            products = products.Where(p => p.Code.Contains(code) || p.Name.Contains(k));
        }

        var result = await products.OrderBy(p => p.Code).ToPagedResultAsync(page, PageSize, ct);
        return new PagedResult<LookupItem>(
            await ToItemsAsync(result.Items, type == LookupType.PurchaseProduct, ct), result.Page, result.PageSize, result.TotalCount);
    }

    /// <summary>
    /// 検索条件の得意先コードから、画面に名称を出すための得意先を探す。無効な得意先も対象にする。
    /// </summary>
    /// <param name="customerCode">得意先コード。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一致した得意先。コードが空、または該当がなければ null。</returns>
    public async Task<LookupItem?> FindCustomerForDisplayAsync(string? customerCode, CancellationToken ct = default)
        => string.IsNullOrWhiteSpace(customerCode)
            ? null
            : await FindByCodeAsync(LookupType.Customer, customerCode, includeInactive: true, ct: ct);

    /// <summary>コードに一致するマスタを返す。</summary>
    /// <param name="type">マスタの種類。</param>
    /// <param name="code">コード。</param>
    /// <param name="includeInactive">無効なものも含めるか。</param>
    /// <param name="parentId">納入先の場合の得意先の Id。</param>
    /// <param name="outstanding">得意先の場合に、無効な得意先を残っているものがある場合に限る画面。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一致した1件（なければ null）。</returns>
    public async Task<LookupItem?> FindByCodeAsync(
        LookupType type, string? code, bool includeInactive = false, int? parentId = null,
        OutstandingFor outstanding = OutstandingFor.None, CancellationToken ct = default)
    {
        if (type == LookupType.Destination)
        {
            // 納入先コードは得意先ごとの番号なので、得意先が決まらないと確定できない。
            var destinationCode = NormalizeCode(code);
            return parentId is null
                ? null
                : await Destinations(parentId, includeInactive)
                    .Where(d => d.Code == destinationCode)
                    .Select(d => new LookupItem(d.Id, d.Code, d.Name, null, null, null)
                    {
                        PostalCode = d.PostalCode, Address = d.Address, Phone = d.Phone,
                    })
                    .FirstOrDefaultAsync(ct);
        }

        if (type == LookupType.SalesOrder)
        {
            return null; // 受注番号は部分一致で検索するので、コードの確定はしない。
        }

        var normalized = NormalizeCode(code);
        if (type == LookupType.Unit)
        {
            return await FindCodeMasterAsync<UnitOfMeasure>(x => x.Code == normalized && (includeInactive || x.IsActive), ct);
        }

        if (type == LookupType.Department)
        {
            return await FindCodeMasterAsync<Department>(x => x.Code == normalized && (includeInactive || x.IsActive), ct);
        }

        if (type == LookupType.Supplier)
        {
            return await db.Suppliers.AsNoTracking()
                .Where(s => s.Code == normalized && (includeInactive || s.IsActive))
                .Select(s => new LookupItem(s.Id, s.Code, s.Name, null, null, null))
                .FirstOrDefaultAsync(ct);
        }

        if (type == LookupType.Employee)
        {
            return await db.Employees.AsNoTracking()
                .Where(e => e.Code == normalized && (includeInactive || e.IsActive))
                .Select(e => new LookupItem(e.Id, e.Code, e.Name, null, null, null))
                .FirstOrDefaultAsync(ct);
        }

        if (type == LookupType.Customer)
        {
            return await Customers(includeInactive, outstanding)
                .Where(c => c.Code == normalized)
                .Select(c => new LookupItem(c.Id, c.Code, c.Name, null, null, null) { IsExportTrade = c.IsExportTrade })
                .FirstOrDefaultAsync(ct);
        }

        var purchase = type == LookupType.PurchaseProduct;
        var product = await db.Products.AsNoTracking()
            .FirstOrDefaultAsync(p => (includeInactive || p.IsActive) && p.Code == normalized && (!purchase || p.InventoryControl != InventoryControl.None), ct);
        return product is null ? null : (await ToItemsAsync([product], purchase, ct))[0];
    }

    /// <summary>候補にする得意先。無効な得意先は、指定した画面で処理するものが残っている場合だけにする。</summary>
    /// <param name="includeInactive">無効な得意先も対象にするか。</param>
    /// <param name="outstanding">残っているものを判定する画面。</param>
    /// <returns>得意先の問い合わせ。</returns>
    private IQueryable<Customer> Customers(bool includeInactive, OutstandingFor outstanding)
    {
        var customers = db.Customers.AsNoTracking().Where(c => includeInactive || c.IsActive);
        if (outstanding == OutstandingFor.None)
        {
            return customers;
        }

        var closing = outstanding == OutstandingFor.Closing;
        return customers.Where(c => c.IsActive
            // 売掛金の残高が0でない。
            || ReceivableLedger.Total(db).Where(l => l.CustomerId == c.Id).Sum(l => l.Amount) != 0
            // 入金の画面では、検収で売上になる前の伝票。締めの画面では、締めの対象になる未請求の伝票と入金。
            || (closing && db.SalesSlips.Billable().Any(s => s.BillingCustomerId == c.Id))
            || (!closing && db.SalesSlips.Any(s => s.BillingCustomerId == c.Id && s.InvoiceId == null && s.Status == SalesSlipStatus.AwaitingAcceptance))
            || (closing && db.Receipts.NotInvoiced().Any(r => r.CustomerId == c.Id)));
    }

    /// <summary>画面の再表示用。選択済みのマスタは、無効になっていても表示する。</summary>
    /// <param name="type">マスタの種類。</param>
    /// <param name="ids">選択済みの Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>Id ごとのマスタ。</returns>
    public async Task<IReadOnlyDictionary<int, LookupItem>> GetByIdsAsync(
        LookupType type, IReadOnlyCollection<int> ids, CancellationToken ct = default)
    {
        if (type == LookupType.Destination)
        {
            return await db.DeliveryDestinations.AsNoTracking()
                .Where(d => ids.Contains(d.Id))
                .Select(d => new LookupItem(d.Id, d.Code, d.Name, null, null, null))
                .ToDictionaryAsync(d => d.Id, ct);
        }

        if (type == LookupType.Department)
        {
            return await db.Departments.AsNoTracking()
                .Where(d => ids.Contains(d.Id))
                .Select(d => new LookupItem(d.Id, d.Code, d.Name, null, null, null))
                .ToDictionaryAsync(d => d.Id, ct);
        }

        if (type == LookupType.Supplier)
        {
            return await db.Suppliers.AsNoTracking()
                .Where(s => ids.Contains(s.Id))
                .Select(s => new LookupItem(s.Id, s.Code, s.Name, null, null, null))
                .ToDictionaryAsync(s => s.Id, ct);
        }

        if (type == LookupType.Employee)
        {
            return await db.Employees.AsNoTracking()
                .Where(e => ids.Contains(e.Id))
                .Select(e => new LookupItem(e.Id, e.Code, e.Name, null, null, null))
                .ToDictionaryAsync(e => e.Id, ct);
        }

        if (type == LookupType.Unit)
        {
            return await db.Units.AsNoTracking()
                .Where(u => ids.Contains(u.Id))
                .Select(u => new LookupItem(u.Id, u.Code, u.Name, null, null, null))
                .ToDictionaryAsync(u => u.Id, ct);
        }

        if (type == LookupType.Customer)
        {
            return await db.Customers.AsNoTracking()
                .Where(c => ids.Contains(c.Id))
                .Select(c => new LookupItem(c.Id, c.Code, c.Name, null, null, null) { IsExportTrade = c.IsExportTrade })
                .ToDictionaryAsync(c => c.Id, ct);
        }

        var products = await db.Products.AsNoTracking().Where(p => ids.Contains(p.Id)).ToListAsync(ct);
        return (await ToItemsAsync(products, type == LookupType.PurchaseProduct, ct)).ToDictionary(p => p.Id);
    }

    /// <summary>受注番号か得意先名で検索する。受注番号の降順。名称欄には受注日と得意先名を出す。</summary>
    /// <param name="keyword">検索の文字列。</param>
    /// <param name="code">そろえたコード。</param>
    /// <param name="page">ページ番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧の1ページ分。</returns>
    private async Task<PagedResult<LookupItem>> SearchSalesOrdersAsync(string? keyword, string code, int page, CancellationToken ct)
    {
        var query =
            from o in db.SalesOrders.AsNoTracking()
            join c in db.Customers on o.CustomerId equals c.Id
            select new { o.Id, o.OrderNumber, o.OrderDate, CustomerName = c.Name };

        if (!string.IsNullOrEmpty(keyword))
        {
            var orderNumber = DocumentNumbers.Upgrade(code);
            query = query.Where(x => x.OrderNumber.Contains(orderNumber) || x.CustomerName.Contains(keyword));
        }

        var result = await query.OrderByDescending(x => x.OrderNumber).ToPagedResultAsync(page, PageSize, ct);
        var items = result.Items
            .Select(x => new LookupItem(x.Id, x.OrderNumber, $"{x.OrderDate:yyyy/MM/dd}　{x.CustomerName}"))
            .ToList();
        return new PagedResult<LookupItem>(items, result.Page, result.PageSize, result.TotalCount);
    }

    /// <summary>納入先の問い合わせを作る。</summary>
    /// <param name="customerId">得意先の Id（指定しない場合は null）。</param>
    /// <param name="includeInactive">無効なものも含めるか。</param>
    /// <returns>納入先の問い合わせ。</returns>
    private IQueryable<DeliveryDestination> Destinations(int? customerId, bool includeInactive)
        => db.DeliveryDestinations.AsNoTracking()
            .Where(d => (includeInactive || d.IsActive) && (customerId == null || d.CustomerId == customerId));

    /// <summary>コードと名称のマスタを検索する。</summary>
    /// <typeparam name="T">マスタの型。</typeparam>
    /// <param name="keyword">検索の文字列。</param>
    /// <param name="code">そろえたコード。</param>
    /// <param name="page">ページ番号。</param>
    /// <param name="includeInactive">無効なものも含めるか。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧の1ページ分。</returns>
    private Task<PagedResult<LookupItem>> SearchCodeMasterAsync<T>(
        string? keyword, string code, int page, bool includeInactive, CancellationToken ct)
        where T : CodeMaster
    {
        var query = db.CodeMasters<T>().AsNoTracking().Where(x => includeInactive || x.IsActive);
        if (!string.IsNullOrEmpty(keyword))
        {
            query = query.Where(x => x.Code.Contains(code) || x.Name.Contains(keyword));
        }

        return query.OrderBy(x => x.Code)
            .Select(x => new LookupItem(x.Id, x.Code, x.Name, null, null, null))
            .ToPagedResultAsync(page, PageSize, ct);
    }

    /// <summary>条件に一致するコードマスタを返す。</summary>
    /// <typeparam name="T">マスタの型。</typeparam>
    /// <param name="predicate">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一致した1件（なければ null）。</returns>
    private Task<LookupItem?> FindCodeMasterAsync<T>(Expression<Func<T, bool>> predicate, CancellationToken ct)
        where T : CodeMaster
        => db.CodeMasters<T>().AsNoTracking()
            .Where(predicate)
            .Select(x => new LookupItem(x.Id, x.Code, x.Name, null, null, null))
            .FirstOrDefaultAsync(ct);

    /// <summary>商品の主要単位の名称。基準単位、または商品の単位から外れているものは null（基準単位）。</summary>
    /// <param name="p">商品。</param>
    /// <param name="extra">商品の追加の単位。</param>
    /// <param name="names">単位の Id から名称への対応。</param>
    /// <returns>主要単位の名称。</returns>
    private static string? PrimaryUnitName(Product p, IReadOnlyList<ProductUnit> extra, Dictionary<int, string> names)
        => p.PrimaryUnitId is { } id && id != p.UnitId && extra.Any(u => u.ProductId == p.Id && u.UnitId == id) ? names[id] : null;

    /// <summary>商品を検索の1件にする（単位と税率を付ける）。</summary>
    /// <param name="products">商品。</param>
    /// <param name="purchase">仕入で使うか（単価を、販売単価でなく仕入単価にし、単価は常に税抜にする）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>検索の結果。</returns>
    private async Task<List<LookupItem>> ToItemsAsync(IReadOnlyList<Product> products, bool purchase, CancellationToken ct)
    {
        var productIds = products.Select(p => p.Id).ToList();
        var extra = await db.ProductUnits.AsNoTracking()
            .Where(u => productIds.Contains(u.ProductId)).OrderBy(u => u.DisplayOrder).ToListAsync(ct);
        var unitIds = products.Select(p => p.UnitId).Concat(extra.Select(u => u.UnitId)).Distinct().ToList();
        var names = await db.Units.AsNoTracking().Where(u => unitIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);

        return products.Select(p => new LookupItem(
            p.Id, p.Code, p.Name, names[p.UnitId], purchase ? p.CostPrice : p.UnitPrice, TaxRateTable.Get(p.TaxCategory, timeProvider.Today()).Label)
        {
            IsTaxable = p.TaxCategory.IsTaxable(),
            IsTaxInclusive = !purchase && p.IsPriceTaxInclusive,
            TaxCategory = (int)p.TaxCategory,
            PrimaryUnit = PrimaryUnitName(p, extra, names),
            Units = extra.Where(u => u.ProductId == p.Id)
                .Select(u => new UnitOption(names[u.UnitId], u.ConversionQuantity, purchase ? u.PurchasePriceFor(p.CostPrice) : u.PriceFor(p.UnitPrice)))
                .Prepend(new UnitOption(names[p.UnitId], 1, purchase ? p.CostPrice : p.UnitPrice))
                .ToList(),
        }).ToList();
    }
}
