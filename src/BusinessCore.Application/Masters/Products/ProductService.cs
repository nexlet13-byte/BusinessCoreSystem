using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Tax;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Masters.Products;

public sealed record ProductListItem(int Id, string Code, string Name, string Unit, decimal UnitPrice, TaxCategory TaxCategory, bool IsActive);

public sealed record ProductSearch(string? Keyword = null, bool IncludeInactive = false, int Page = 1);

/// <summary>商品マスタの管理。得意先と同じく、物理削除せずに無効化する。</summary>
public sealed class ProductService(IAppDbContext db)
{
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
            select new ProductListItem(p.Id, p.Code, p.Name, u.Name, p.UnitPrice, p.TaxCategory, p.IsActive))
            .ToPagedResultAsync(search.Page, cancellationToken: ct);
    }

    public async Task<ProductInput> GetForEditAsync(int id, CancellationToken ct = default)
    {
        var product = await db.Products.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, ct)
            ?? throw NotFoundException.For<Product>(id);
        var input = ProductInput.From(product);
        input.Units = await db.ProductUnits.AsNoTracking()
            .Where(u => u.ProductId == id).OrderBy(u => u.DisplayOrder)
            .Select(u => new ProductUnitInput { UnitId = u.UnitId, ConversionQuantity = u.ConversionQuantity, UnitPrice = u.UnitPrice })
            .ToListAsync(ct);
        return input;
    }

    public async Task<int> CreateAsync(ProductInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        await EnsureCodeIsUniqueAsync(input.Code, excludeId: null, ct);
        await EnsureUnitIsSelectableAsync(input.UnitId, currentUnitId: null, ct);
        var units = await PrepareUnitsAsync(input, currentUnitIds: [], ct);

        var product = new Product();
        input.ApplyTo(product);
        db.Products.Add(product);
        // 商品と単位は、1回の保存（1つのトランザクション）で登録する。
        AddUnits(product, units);
        await db.SaveChangesAsync(ct);
        return product.Id;
    }

    public async Task UpdateAsync(int id, ProductInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var product = await db.Products.SingleOrDefaultAsync(p => p.Id == id, ct)
            ?? throw NotFoundException.For<Product>(id);
        await EnsureCodeIsUniqueAsync(input.Code, excludeId: id, ct);
        await EnsureUnitIsSelectableAsync(input.UnitId, product.UnitId, ct);
        var existing = await db.ProductUnits.Where(u => u.ProductId == id).ToListAsync(ct);
        var units = await PrepareUnitsAsync(input, existing.Select(u => u.UnitId).ToList(), ct);

        input.ApplyTo(product);
        // 単位だけを変えた場合も商品の行バージョンで排他できるように、商品を更新済みにする。
        db.MarkModified(product);
        // 単位は画面で並べ直して登録するので、一度消して入れ直す。
        db.ProductUnits.RemoveRange(existing);
        AddUnits(product, units);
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
        return rows;
    }

    private void SyncUnits(Product product, List<ProductUnit> existing, List<ProductUnitInput> rows)
    {
        var byUnit = existing.ToDictionary(u => u.UnitId);
        var kept = new HashSet<int>();
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (byUnit.TryGetValue(row.UnitId!.Value, out var current))
            {
                kept.Add(current.UnitId);
                current.ConversionQuantity = row.ConversionQuantity!.Value;
                current.UnitPrice = row.UnitPrice;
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
                    DisplayOrder = i + 1,
                });
            }
        }

        db.ProductUnits.RemoveRange(existing.Where(u => !kept.Contains(u.UnitId)));
    }

    private void AddUnits(Product product, List<ProductUnitInput> rows)
    {
        db.ProductUnits.AddRange(rows.Select((r, i) => new ProductUnit
        {
            Product = product,
            UnitId = r.UnitId!.Value,
            ConversionQuantity = r.ConversionQuantity!.Value,
            UnitPrice = r.UnitPrice,
            DisplayOrder = i + 1,
        }));
    }

    /// <summary>無効な単位は新しく選べない（登録済みの商品がそのまま使うのはよい）。</summary>
    private async Task EnsureUnitIsSelectableAsync(int? unitId, int? currentUnitId, CancellationToken ct)
    {
        if (!await db.Units.AnyAsync(u => u.Id == unitId && (u.IsActive || u.Id == currentUnitId), ct))
        {
            throw new DomainException("単位を選択してください。");
        }
    }

    private async Task EnsureCodeIsUniqueAsync(string code, int? excludeId, CancellationToken ct)
    {
        var normalized = code.Trim().ToUpperInvariant();
        if (await db.Products.AnyAsync(p => p.Code == normalized && p.Id != excludeId, ct))
        {
            throw new DomainException($"商品コード「{normalized}」はすでに使われています。");
        }
    }
}
