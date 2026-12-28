using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Inventory;

/// <summary>在庫一覧の集計の単位。</summary>
public enum InventoryGrouping
{
    /// <summary>商品 × 倉庫ごと。</summary>
    ByProductWarehouse = 1,

    /// <summary>商品ごと（全倉庫の合計）。</summary>
    ByProduct = 2,
}

/// <summary>在庫一覧の検索条件。</summary>
/// <param name="WarehouseId">倉庫の Id（空なら全倉庫。商品ごとの集計では使わない）。</param>
/// <param name="ProductCode">商品コード（空なら全商品。前方一致）。</param>
/// <param name="Page">ページ番号。</param>
/// <param name="Grouping">集計の単位。</param>
public sealed record InventorySearch(
    int? WarehouseId = null, string? ProductCode = null, int Page = 1, InventoryGrouping Grouping = InventoryGrouping.ByProductWarehouse);

/// <summary>在庫一覧の1行（商品 × 倉庫、または商品ごとの全倉庫の合計）。</summary>
/// <param name="ProductCode">商品コード。</param>
/// <param name="ProductName">商品名。</param>
/// <param name="UnitName">基準単位の名称。</param>
/// <param name="WarehouseName">倉庫名（コード付き。商品ごとの集計では空）。</param>
/// <param name="Quantity">数量（基準単位）。</param>
/// <param name="Amount">評価額（円）。</param>
/// <param name="WarehouseCount">在庫がある倉庫の数（商品ごとの集計で使う）。</param>
/// <param name="WarehouseId">倉庫の Id（商品ごとの集計では null。受払簿へのリンク用）。</param>
public sealed record InventoryRow(
    string ProductCode, string ProductName, string UnitName, string WarehouseName, decimal Quantity, decimal Amount, int WarehouseCount = 1,
    int? WarehouseId = null)
{
    /// <summary>この商品の在庫単位（在庫単位を決めていなければ基準単位と同じ）。</summary>
    public StockUnitInfo StockUnit { get; init; } = StockUnitInfo.Base;

    /// <summary>平均単価（評価額 ÷ 数量。数量が0なら null）。表示用で、小数3桁に丸める。</summary>
    public decimal? AverageUnitCost
        => Quantity == 0 ? null : decimal.Round(Amount / Quantity, Domain.Masters.Product.CostPriceDecimalPlaces, MidpointRounding.AwayFromZero);
}

/// <summary>在庫一覧の結果。</summary>
/// <param name="Rows">1ページ分の行。</param>
/// <param name="TotalAmount">条件に合う在庫の評価額の合計（全ページ）。</param>
public sealed record InventoryListResult(PagedResult<InventoryRow> Rows, decimal TotalAmount);

/// <summary>倉庫の選択肢。</summary>
/// <param name="Id">倉庫の Id。</param>
/// <param name="Label">表示名（コードと名称）。</param>
public sealed record WarehouseOption(int Id, string Label);

/// <summary>在庫の照会（商品 × 倉庫の数量と評価額）。</summary>
/// <param name="db">データベース。</param>
public sealed class InventoryService(IAppDbContext db)
{
    /// <summary>一覧の1ページの件数。</summary>
    private const int PageSize = 50;

    /// <summary>画面の選択肢にする倉庫を、コード順で返す。</summary>
    /// <param name="activeOnly">有効な倉庫だけにするか。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>倉庫の選択肢。</returns>
    public async Task<IReadOnlyList<WarehouseOption>> WarehouseOptionsAsync(bool activeOnly, CancellationToken ct = default)
    {
        var warehouses = await db.Warehouses.AsNoTracking().Where(w => !activeOnly || w.IsActive).OrderBy(w => w.Code)
            .Select(w => new { w.Id, w.Code, w.Name }).ToListAsync(ct);
        return warehouses.Select(w => new WarehouseOption(w.Id, $"{w.Code} {w.Name}")).ToList();
    }

    /// <summary>会社マスタの既定の倉庫の Id（なければ null）。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>倉庫の Id。</returns>
    public async Task<int?> DefaultWarehouseIdAsync(CancellationToken ct = default)
        => await db.CompanyProfiles.AsNoTracking().Select(c => c.DefaultWarehouseId).FirstOrDefaultAsync(ct);

    /// <summary>在庫を、商品コード・倉庫コードの順で返す。数量も評価額も0の行は出さない。</summary>
    /// <param name="search">検索条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>在庫の一覧と評価額の合計。</returns>
    public async Task<InventoryListResult> SearchAsync(InventorySearch search, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(search);
        var query = from b in db.InventoryBalances.AsNoTracking()
                    join p in db.Products.AsNoTracking() on b.ProductId equals p.Id
                    join u in db.Units.AsNoTracking() on p.UnitId equals u.Id
                    join w in db.Warehouses.AsNoTracking() on b.WarehouseId equals w.Id
                    where b.Quantity != 0 || b.Amount != 0
                    select new { b, p, u, w };
        var byProduct = search.Grouping == InventoryGrouping.ByProduct;
        if (!byProduct && search.WarehouseId is { } warehouseId)
        {
            query = query.Where(x => x.b.WarehouseId == warehouseId);
        }

        var code = Lookup.MasterLookupService.NormalizeCode(search.ProductCode);
        if (code.Length > 0)
        {
            query = query.Where(x => x.p.Code.StartsWith(code));
        }

        var total = await query.SumAsync(x => (decimal?)x.b.Amount, ct) ?? 0;
        if (byProduct)
        {
            var grouped = await query.GroupBy(x => new { x.p.Code, x.p.Name, UnitName = x.u.Name })
                .Select(g => new { g.Key.Code, g.Key.Name, g.Key.UnitName, Quantity = g.Sum(x => x.b.Quantity), Amount = g.Sum(x => x.b.Amount), Count = g.Count() })
                .OrderBy(r => r.Code)
                .ToPagedResultAsync(search.Page, PageSize, ct);
            var stock = await StockUnitInfo.LoadAsync(db, grouped.Items.Select(r => r.Code).ToList(), ct);
            var items = grouped.Items.Select(r => new InventoryRow(r.Code, r.Name, r.UnitName, string.Empty, r.Quantity, r.Amount, r.Count)
            {
                StockUnit = stock.GetValueOrDefault(r.Code, StockUnitInfo.Base),
            }).ToList();
            return new InventoryListResult(new PagedResult<InventoryRow>(items, grouped.Page, grouped.PageSize, grouped.TotalCount), total);
        }

        var rows = await query.OrderBy(x => x.p.Code).ThenBy(x => x.w.Code)
            .Select(x => new InventoryRow(x.p.Code, x.p.Name, x.u.Name, x.w.Code + " " + x.w.Name, x.b.Quantity, x.b.Amount, 1, x.b.WarehouseId))
            .ToPagedResultAsync(search.Page, PageSize, ct);
        var stockUnits = await StockUnitInfo.LoadAsync(db, rows.Items.Select(r => r.ProductCode).Distinct().ToList(), ct);
        var withUnits = rows.Items.Select(r => r with { StockUnit = stockUnits.GetValueOrDefault(r.ProductCode, StockUnitInfo.Base) }).ToList();
        return new InventoryListResult(new PagedResult<InventoryRow>(withUnits, rows.Page, rows.PageSize, rows.TotalCount), total);
    }
}
