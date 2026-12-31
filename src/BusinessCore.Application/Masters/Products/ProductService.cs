using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Purchasing;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Masters.Products;

/// <summary>商品一覧の1行。</summary>
/// <param name="Id">主キー。</param>
/// <param name="Code">商品コード。</param>
/// <param name="Name">商品名。</param>
/// <param name="Unit">単位名。</param>
/// <param name="UnitPrice">標準単価（税込か税抜かは <paramref name="IsPriceTaxInclusive"/>）。</param>
/// <param name="TaxCategory">税区分。</param>
/// <param name="IsActive">有効か。</param>
/// <param name="IsPriceTaxInclusive">単価が税込か。</param>
public sealed record ProductListItem(
    int Id, string Code, string Name, string Unit, decimal UnitPrice, TaxCategory TaxCategory, bool IsActive, bool IsPriceTaxInclusive);

/// <summary>商品の検索条件。</summary>
/// <param name="Keyword">コードか名称の一部。</param>
/// <param name="IncludeInactive">無効なものも含めるか。</param>
/// <param name="Page">ページ番号。</param>
public sealed record ProductSearch(string? Keyword = null, bool IncludeInactive = false, int Page = 1);

/// <summary>編集画面に出す、いまは変えられない設定とその理由。</summary>
/// <param name="InventorySettings">在庫区分・評価方法を変えられない理由。変えられるときは null。</param>
/// <param name="BaseUnit">基準単位を変えられない理由。変えられるときは null。</param>
public sealed record ProductChangeLocks(string? InventorySettings, string? BaseUnit);

/// <summary>商品マスタの管理。得意先と同じく、物理削除せずに無効化する。</summary>
/// <param name="db">データベース。</param>
public sealed class ProductService(IAppDbContext db)
{
    /// <summary>商品を検索する。</summary>
    /// <param name="search">検索条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧の1ページ分。</returns>
    public Task<PagedResult<ProductListItem>> SearchAsync(ProductSearch search, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(search);

        var query = db.Products.AsNoTracking();
        if (!search.IncludeInactive)
        {
            query = query.Where(p => p.IsActive);
        }

        if (!string.IsNullOrWhiteSpace(search.Keyword))
        {
            var k = search.Keyword.Trim();
            query = query.Where(p => p.Code.Contains(k) || p.Name.Contains(k));
        }

        return (
            from p in query
            join u in db.Units on p.UnitId equals u.Id
            orderby p.Code
            select new ProductListItem(p.Id, p.Code, p.Name, u.Name, p.UnitPrice, p.TaxCategory, p.IsActive, p.IsPriceTaxInclusive))
            .ToPagedResultAsync(search.Page, cancellationToken: ct);
    }

    /// <summary>編集画面の入力内容を返す。</summary>
    /// <param name="id">商品の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>入力内容。</returns>
    public async Task<ProductInput> GetForEditAsync(int id, CancellationToken ct = default)
    {
        var product = await db.Products.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, ct)
            ?? throw NotFoundException.For<Product>(id);
        var input = ProductInput.From(product);
        input.Units = await db.ProductUnits.AsNoTracking()
            .Where(u => u.ProductId == id).OrderBy(u => u.DisplayOrder)
            .Select(u => new ProductUnitInput { UnitId = u.UnitId, ConversionQuantity = u.ConversionQuantity, UnitPrice = u.UnitPrice, PurchasePrice = u.PurchasePrice })
            .ToListAsync(ct);
        input.LoadDefaultUnits(product);
        return input;
    }

    /// <summary>商品と単位を登録する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>登録した Id。</returns>
    public async Task<int> CreateAsync(ProductInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        await EnsureCodeIsUniqueAsync(input.Code, excludeId: null, ct);
        await EnsureUnitIsSelectableAsync(input.UnitId, currentUnitId: null, ct);
        var units = await PrepareUnitsAsync(input, currentUnitIds: [], ct);

        var product = new Product();
        input.ApplyTo(product);
        input.ApplyDefaultUnits(product);
        db.Products.Add(product);
        // 商品と単位は、1回の保存（1つのトランザクション）で登録する。
        AddUnits(product, units, input.IncludeCost);
        await db.SaveChangesAsync(ct);
        return product.Id;
    }

    /// <summary>編集画面に出す、変えられない設定の理由を調べる。</summary>
    /// <param name="id">商品の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>変えられない設定の理由（変えられるものは null）。</returns>
    public async Task<ProductChangeLocks> GetChangeLocksAsync(int id, CancellationToken ct = default)
        => new(
            await HasStockAsync(id, ct) && await IsStockControlledAsync(id, ct)
                ? Product.StockRemainsMessage
                : await HasOpenPurchasingAsync(id, ct) ? Product.OpenPurchasingMessage : null,
            await IsInUseAsync(id, ct) ? Product.BaseUnitInUseMessage : null);

    /// <summary>商品が、いま在庫を管理する区分かを調べる。</summary>
    /// <param name="productId">商品の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>在庫を管理する区分なら true。</returns>
    private Task<bool> IsStockControlledAsync(int productId, CancellationToken ct)
        => db.Products.AnyAsync(p => p.Id == productId && p.InventoryControl != InventoryControl.None, ct);

    /// <summary>全倉庫に、数量か評価額が0でない在庫があるかを調べる。</summary>
    /// <param name="productId">商品の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>残っていれば true。</returns>
    private Task<bool> HasStockAsync(int productId, CancellationToken ct)
        => db.InventoryBalances.AnyAsync(b => b.ProductId == productId && (b.Quantity != 0 || b.Amount != 0), ct);

    /// <summary>
    /// 未仕入の入荷（取り消していない入荷）、入荷待ちの発注残、検収待ちの出荷（出荷して在庫を払い出したが、売上と売上原価が未計上のもの）が
    /// あるかを調べる。仕入（請求書）を確定した入荷・返品は、未仕入に数えない。
    /// </summary>
    /// <param name="productId">商品の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>あれば true。</returns>
    private async Task<bool> HasOpenPurchasingAsync(int productId, CancellationToken ct)
        => await db.Receivings.AnyAsync(r => r.Status == ReceivingStatus.Received && r.SupplierInvoiceId == null && r.Lines.Any(l => l.ProductId == productId), ct)
           || await db.PurchaseReturns.AnyAsync(r => r.Status == PurchaseReturnStatus.Returned && r.SupplierInvoiceId == null && r.Lines.Any(l => l.ProductId == productId), ct)
           || await db.PurchaseOrders
               .Where(o => o.Status == PurchaseOrderStatus.Ordered || o.Status == PurchaseOrderStatus.PartiallyReceived)
               .SelectMany(o => o.Lines)
               .AnyAsync(l => l.ProductId == productId && l.Quantity * l.ConversionQuantity > l.ReceivedQuantity, ct)
           || await db.SalesSlips
               .Where(s => s.Status == SalesSlipStatus.AwaitingAcceptance)
               .SelectMany(s => s.Lines)
               .AnyAsync(l => l.ProductId == productId && l.CostKind == SalesLineCostKind.StockIssue, ct);

    /// <summary>受注・売上・発注・入荷・在庫の受払のどれかに、商品が使われているかを調べる。</summary>
    /// <param name="productId">商品の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>使われていれば true。</returns>
    private async Task<bool> IsInUseAsync(int productId, CancellationToken ct)
        => await db.InventoryMovements.AnyAsync(m => m.ProductId == productId, ct)
           || await db.InventoryBalances.AnyAsync(b => b.ProductId == productId, ct)
           || await db.SalesOrders.SelectMany(o => o.Lines).AnyAsync(l => l.ProductId == productId, ct)
           || await db.SalesSlips.SelectMany(s => s.Lines).AnyAsync(l => l.ProductId == productId, ct)
           || await db.PurchaseOrders.SelectMany(o => o.Lines).AnyAsync(l => l.ProductId == productId, ct)
           || await db.Receivings.SelectMany(r => r.Lines).AnyAsync(l => l.ProductId == productId, ct)
           || await db.PurchaseReturns.SelectMany(r => r.Lines).AnyAsync(l => l.ProductId == productId, ct);

    /// <summary>商品と単位を更新する。</summary>
    /// <param name="id">商品の Id。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task UpdateAsync(int id, ProductInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var product = await db.Products.SingleOrDefaultAsync(p => p.Id == id, ct)
            ?? throw NotFoundException.For<Product>(id);
        await EnsureCodeIsUniqueAsync(input.Code, excludeId: id, ct);
        await EnsureUnitIsSelectableAsync(input.UnitId, product.UnitId, ct);
        var existing = await db.ProductUnits.Where(u => u.ProductId == id).ToListAsync(ct);
        var units = await PrepareUnitsAsync(input, existing.Select(u => u.UnitId).ToList(), ct);

        // 在庫区分・評価方法・基準単位は、変えるときだけ、変えてよい状態かを調べる（調べる問い合わせは、変えるときだけ行う）。
        if (input.InventoryControl != product.InventoryControl || input.InventoryValuation != product.InventoryValuation)
        {
            product.EnsureInventorySettingsChangeable(
                input.InventoryControl, input.InventoryValuation, await HasStockAsync(id, ct), await HasOpenPurchasingAsync(id, ct));
        }

        if (input.UnitId is { } newUnitId && newUnitId != product.UnitId)
        {
            product.EnsureBaseUnitChangeable(newUnitId, await IsInUseAsync(id, ct));
        }

        input.ApplyTo(product);
        input.ApplyDefaultUnits(product);
        // 単位だけを変えた場合も商品の行バージョンで排他できるように、商品を更新済みにする。
        db.MarkModified(product);
        // 単位は、同じものは更新、なくなったものは削除、増えたものは追加にする（作成者・作成日時を書き換えない）。
        SyncUnits(product, existing, units, input.IncludeCost);
        if (input.RowVersion is not null)
        {
            db.SetOriginalRowVersion(product, input.RowVersion);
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

    /// <summary>追加の単位を確認し、空の行を除いた一覧にする。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="currentUnitIds">登録済みの単位の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>保存する単位の一覧。</returns>
    private async Task<List<ProductUnitInput>> PrepareUnitsAsync(
        ProductInput input, IReadOnlyCollection<int> currentUnitIds, CancellationToken ct)
    {
        var rows = input.Units.Where(u => !u.IsBlank).ToList();
        foreach (var row in rows)
        {
            if (row.UnitId is null)
            {
                throw new DomainException("追加する単位の「単位」を選択してください。");
            }

            if (row.ConversionQuantity is null)
            {
                throw new DomainException("追加する単位の「換算数量」を入力してください。");
            }

            await EnsureUnitIsSelectableAsync(row.UnitId, currentUnitIds.Contains(row.UnitId.Value) ? row.UnitId : null, ct);
        }

        // 単位は名称で見分けるので、同じ名称の単位は1つの商品に重ねて登録できない。
        var unitIds = rows.Select(r => r.UnitId!.Value).Append(input.UnitId!.Value).Distinct().ToList();
        var names = await db.Units.Where(u => unitIds.Contains(u.Id)).Select(u => u.Name).ToListAsync(ct);
        if (names.Distinct().Count() != names.Count)
        {
            throw new DomainException("同じ名称の単位は、1つの商品に重ねて登録できません。");
        }

        ProductUnit.Validate(input.UnitId!.Value, rows.Select(r => (r.UnitId!.Value, r.ConversionQuantity!.Value, r.UnitPrice)).ToList());
        if (input.IncludeCost && rows.Any(r => r.PurchasePrice is { } p
            && (p < 0 || p > Product.MaxCostPrice * ProductUnit.MaxConversion || decimal.Round(p, ProductUnit.PurchasePriceDecimalPlaces) != p)))
        {
            throw new DomainException("仕入単価は、0以上の小数3桁までで、範囲内の値を入力してください。");
        }

        return rows;
    }

    /// <summary>登録済みの単位を、入力した単位の一覧に合わせる。</summary>
    /// <param name="product">商品。</param>
    /// <param name="existing">登録済みの単位。</param>
    /// <param name="rows">入力した単位。</param>
    /// <param name="includeCost">仕入単価を扱ってよいか（false なら、既存の仕入単価を変えない）。</param>
    private void SyncUnits(Product product, List<ProductUnit> existing, List<ProductUnitInput> rows, bool includeCost)
    {
        var byUnit = existing.ToDictionary(u => u.UnitId);
        var kept = new HashSet<int>();
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (byUnit.TryGetValue(row.UnitId!.Value, out var current))
            {
                // 仕入単価は単位ごとの金額なので、換算数量だけ変えると1基準単位あたりの単価が黙って変わる。原価の権限がない利用者には、直せない。
                if (!includeCost && current.PurchasePrice is not null && current.ConversionQuantity != row.ConversionQuantity)
                {
                    throw new DomainException("仕入単価が登録されている単位の換算数量は、「原価」の権限がある利用者だけが変更できます。");
                }

                kept.Add(current.UnitId);
                current.ConversionQuantity = row.ConversionQuantity!.Value;
                current.UnitPrice = row.UnitPrice;
                if (includeCost)
                {
                    current.PurchasePrice = row.PurchasePrice;
                }

                current.DisplayOrder = i + 1;
            }
            else
            {
                db.ProductUnits.Add(new ProductUnit
                {
                    Product = product,
                    UnitId = row.UnitId.Value,
                    ConversionQuantity = row.ConversionQuantity!.Value,
                    UnitPrice = row.UnitPrice,
                    PurchasePrice = includeCost ? row.PurchasePrice : null,
                    DisplayOrder = i + 1,
                });
            }
        }

        db.ProductUnits.RemoveRange(existing.Where(u => !kept.Contains(u.UnitId)));
    }

    /// <summary>新しい商品に単位を追加する。</summary>
    /// <param name="product">商品。</param>
    /// <param name="rows">入力した単位。</param>
    /// <param name="includeCost">仕入単価を扱ってよいか（false なら、送られた仕入単価は保存しない）。</param>
    private void AddUnits(Product product, List<ProductUnitInput> rows, bool includeCost)
    {
        db.ProductUnits.AddRange(rows.Select((r, i) => new ProductUnit
        {
            Product = product,
            UnitId = r.UnitId!.Value,
            ConversionQuantity = r.ConversionQuantity!.Value,
            UnitPrice = r.UnitPrice,
            PurchasePrice = includeCost ? r.PurchasePrice : null,
            DisplayOrder = i + 1,
        }));
    }

    /// <summary>無効な単位は新しく選べない（登録済みの商品がそのまま使うのはよい）。</summary>
    /// <param name="unitId">選んだ単位の Id。</param>
    /// <param name="currentUnitId">いま使っている単位の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task EnsureUnitIsSelectableAsync(int? unitId, int? currentUnitId, CancellationToken ct)
    {
        if (!await db.Units.AnyAsync(u => u.Id == unitId && (u.IsActive || u.Id == currentUnitId), ct))
        {
            throw new DomainException("単位を選択してください。");
        }
    }

    /// <summary>商品コードが重複していないかを確かめる。</summary>
    /// <param name="code">商品コード。</param>
    /// <param name="excludeId">確認から除く Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task EnsureCodeIsUniqueAsync(string code, int? excludeId, CancellationToken ct)
    {
        var normalized = code.Trim().ToUpperInvariant();
        if (await db.Products.AnyAsync(p => p.Code == normalized && p.Id != excludeId, ct))
        {
            throw new DomainException($"商品コード「{normalized}」はすでに使われています。");
        }
    }
}
