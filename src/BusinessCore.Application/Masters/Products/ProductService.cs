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
        return ProductInput.From(product);
    }

    public async Task<int> CreateAsync(ProductInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        await EnsureCodeIsUniqueAsync(input.Code, excludeId: null, ct);
        await EnsureUnitIsSelectableAsync(input.UnitId, currentUnitId: null, ct);

        var product = new Product();
        input.ApplyTo(product);
        db.Products.Add(product);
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

        input.ApplyTo(product);
        if (input.RowVersion is not null)
        {
            db.SetOriginalRowVersion(product, Convert.FromBase64String(input.RowVersion));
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
