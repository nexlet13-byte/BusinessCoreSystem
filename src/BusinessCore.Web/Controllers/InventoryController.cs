using BusinessCore.Application.Inventory;
using BusinessCore.Domain.Permissions;
using BusinessCore.Web.Infrastructure;
using BusinessCore.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>在庫一覧（商品 × 倉庫の数量と評価額）。</summary>
[RequirePermission(PermissionFeature.Inventory, PermissionLevel.View)]
public sealed class InventoryController(InventoryService service) : AppController
{
    /// <summary>在庫一覧を表示する。</summary>
    /// <param name="warehouseId">倉庫の Id（空なら全倉庫）。</param>
    /// <param name="productCode">商品コード（前方一致）。</param>
    /// <param name="grouping">集計の単位（商品 × 倉庫ごと／商品ごと）。</param>
    /// <param name="page">ページ番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Index(
        int? warehouseId, string? productCode, InventoryGrouping grouping = InventoryGrouping.ByProductWarehouse, int page = 1, CancellationToken ct = default)
    {
        if (!Enum.IsDefined(grouping))
        {
            grouping = InventoryGrouping.ByProductWarehouse;
        }

        var result = await service.SearchAsync(new InventorySearch(warehouseId, productCode, page, grouping), ct);
        ViewBag.Warehouses = await service.WarehouseOptionsAsync(activeOnly: false, ct);
        ViewBag.WarehouseId = warehouseId;
        ViewBag.ProductCode = productCode;
        ViewBag.Grouping = grouping;
        ViewBag.Pager = PagerViewModel.From(result.Rows, new Dictionary<string, string?>
        {
            ["warehouseId"] = warehouseId?.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["productCode"] = productCode,
            ["grouping"] = ((int)grouping).ToString(System.Globalization.CultureInfo.InvariantCulture),
        });
        return View(result);
    }
}
