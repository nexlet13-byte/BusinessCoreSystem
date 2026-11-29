using System.Text;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Tax;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Lookup;

public enum LookupType
{
    Customer,
    Product,
}

/// <summary>検索画面とコード入力で使うマスタの1件。単位・単価・税率は商品のときだけ入る。</summary>
public sealed record LookupItem(int Id, string Code, string Name, string? Unit = null, decimal? UnitPrice = null, string? TaxLabel = null);

/// <summary>伝票入力で使うマスタの検索。新しく選べるのは有効なマスタだけ。</summary>
public sealed class MasterLookupService(IAppDbContext db, TimeProvider timeProvider)
{
    private const int PageSize = 10;

    /// <summary>入力されたコードを、全角英数字や小文字でも一致するようにそろえる。</summary>
    public static string NormalizeCode(string? code)
        => (code ?? string.Empty).Normalize(NormalizationForm.FormKC).Trim().ToUpperInvariant();

    public async Task<PagedResult<LookupItem>> SearchAsync(
        LookupType type, string? keyword, int page, CancellationToken ct = default)
    {
        var k = keyword?.Trim();
        var code = NormalizeCode(keyword);

        if (type == LookupType.Customer)
        {
            var customers = db.Customers.AsNoTracking().Where(c => c.IsActive);
            if (!string.IsNullOrEmpty(k))
            {
                customers = customers.Where(c => c.Code.Contains(code) || c.Name.Contains(k) || (c.NameKana != null && c.NameKana.Contains(k)));
            }

            return await customers.OrderBy(c => c.Code)
                .Select(c => new LookupItem(c.Id, c.Code, c.Name, null, null, null))
                .ToPagedResultAsync(page, PageSize, ct);
        }

        var products = db.Products.AsNoTracking().Where(p => p.IsActive);
        if (!string.IsNullOrEmpty(k))
        {
            products = products.Where(p => p.Code.Contains(code) || p.Name.Contains(k));
        }

        var result = await products.OrderBy(p => p.Code).ToPagedResultAsync(page, PageSize, ct);
        return new PagedResult<LookupItem>(result.Items.Select(ToItem).ToList(), result.Page, result.PageSize, result.TotalCount);
    }

    public async Task<LookupItem?> FindByCodeAsync(LookupType type, string? code, CancellationToken ct = default)
    {
        var normalized = NormalizeCode(code);
        if (type == LookupType.Customer)
        {
            return await db.Customers.AsNoTracking()
                .Where(c => c.IsActive && c.Code == normalized)
                .Select(c => new LookupItem(c.Id, c.Code, c.Name, null, null, null))
                .FirstOrDefaultAsync(ct);
        }

        var product = await db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.IsActive && p.Code == normalized, ct);
        return product is null ? null : ToItem(product);
    }

    /// <summary>画面の再表示用。選択済みのマスタは、無効になっていても表示する。</summary>
    public async Task<IReadOnlyDictionary<int, LookupItem>> GetByIdsAsync(
        LookupType type, IReadOnlyCollection<int> ids, CancellationToken ct = default)
    {
        if (type == LookupType.Customer)
        {
            return await db.Customers.AsNoTracking()
                .Where(c => ids.Contains(c.Id))
                .Select(c => new LookupItem(c.Id, c.Code, c.Name, null, null, null))
                .ToDictionaryAsync(c => c.Id, ct);
        }

        var products = await db.Products.AsNoTracking().Where(p => ids.Contains(p.Id)).ToListAsync(ct);
        return products.Select(ToItem).ToDictionary(p => p.Id);
    }

    private LookupItem ToItem(Product p)
        => new(p.Id, p.Code, p.Name, p.Unit, p.UnitPrice, TaxRateTable.Get(p.TaxCategory, timeProvider.Today()).Label);
}
