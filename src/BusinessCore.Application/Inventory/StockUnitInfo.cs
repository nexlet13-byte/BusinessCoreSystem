using BusinessCore.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Inventory;

/// <summary>商品の在庫単位（在庫一覧・受払簿で最初に見る単位）。在庫の数量そのものは、いつも基準単位。</summary>
/// <param name="Name">在庫単位の名称。</param>
/// <param name="Conversion">換算数量（この単位1つが基準単位いくつか）。</param>
public sealed record StockUnitInfo(string Name, decimal Conversion)
{
    /// <summary>基準単位と同じ（在庫単位を決めていない）ときの値。画面は、数量をそのまま表示する。</summary>
    public static StockUnitInfo Base { get; } = new(string.Empty, 1);

    /// <summary>
    /// 商品コードごとの在庫単位を求める。在庫単位が空、または商品の単位から外れているものは、基準単位として扱う。
    /// </summary>
    /// <param name="db">データベース。</param>
    /// <param name="productCodes">商品コード。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>商品コードから在庫単位への対応（在庫単位を決めている商品だけ）。</returns>
    internal static async Task<Dictionary<string, StockUnitInfo>> LoadAsync(
        IAppDbContext db, IReadOnlyCollection<string> productCodes, CancellationToken ct)
    {
        var products = await db.Products.AsNoTracking()
            .Where(p => productCodes.Contains(p.Code) && p.StockUnitId != null && p.StockUnitId != p.UnitId)
            .Select(p => new { p.Id, p.Code, StockUnitId = p.StockUnitId!.Value })
            .ToListAsync(ct);
        if (products.Count == 0)
        {
            return [];
        }

        var ids = products.Select(p => p.Id).ToList();
        var conversions = await (from pu in db.ProductUnits.AsNoTracking()
                                 join u in db.Units.AsNoTracking() on pu.UnitId equals u.Id
                                 where ids.Contains(pu.ProductId)
                                 select new { pu.ProductId, pu.UnitId, u.Name, pu.ConversionQuantity }).ToListAsync(ct);
        var result = new Dictionary<string, StockUnitInfo>();
        foreach (var p in products)
        {
            var unit = conversions.FirstOrDefault(c => c.ProductId == p.Id && c.UnitId == p.StockUnitId);
            if (unit is not null)
            {
                result[p.Code] = new StockUnitInfo(unit.Name, unit.ConversionQuantity);
            }
        }

        return result;
    }
}
