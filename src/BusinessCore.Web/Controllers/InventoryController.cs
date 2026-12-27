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
    /// <param name="page">ページ番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Index(int? warehouseId, string? productCode, int page = 1, CancellationToken ct = default)
    {
        var result = await service.SearchAsync(new InventorySearch(warehouseId, productCode, page), ct);
        ViewBag.Warehouses = await service.WarehouseOptionsAsync(activeOnly: false, ct);
        ViewBag.WarehouseId = warehouseId;
        ViewBag.ProductCode = productCode;
        ViewBag.Pager = PagerViewModel.From(result.Rows, new Dictionary<string, string?>
        {
            ["warehouseId"] = warehouseId?.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["productCode"] = productCode,
        });
        return View(result);
    }
}
