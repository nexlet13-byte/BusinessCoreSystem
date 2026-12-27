using BusinessCore.Application.Inventory;
using BusinessCore.Application.Lookup;
using BusinessCore.Domain.Permissions;
using BusinessCore.Web.Infrastructure;
using BusinessCore.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>受払簿（商品ごとの在庫の受払）。</summary>
[RequirePermission(PermissionFeature.Inventory, PermissionLevel.View)]
public sealed class InventoryMovementsController(
    InventoryMovementService service, InventoryService inventory, MasterLookupService lookup) : AppController
{
    /// <summary>受払簿を表示する。商品を選ぶまでは、条件の入力だけを出す。</summary>
    /// <param name="productCode">商品コード。</param>
    /// <param name="warehouseId">倉庫の Id（空なら全倉庫の合計）。</param>
    /// <param name="from">期間の始まり。</param>
    /// <param name="to">期間の終わり。</param>
    /// <param name="order">並び順（日付順／登録順）。</param>
    /// <param name="page">ページ番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Index(
        string? productCode, int? warehouseId, DateOnly? from, DateOnly? to,
        InventoryMovementOrder order = InventoryMovementOrder.ByDate, int page = 1, CancellationToken ct = default)
    {
        if (!Enum.IsDefined(order))
        {
            order = InventoryMovementOrder.ByDate;
        }

        ViewBag.Warehouses = await inventory.WarehouseOptionsAsync(activeOnly: false, ct);
        ViewBag.ProductCode = productCode;
        ViewBag.WarehouseId = warehouseId;
        ViewBag.From = from;
        ViewBag.To = to;
        ViewBag.Order = order;
        ViewBag.Searched = !string.IsNullOrWhiteSpace(productCode);
        var product = string.IsNullOrWhiteSpace(productCode)
            ? null
            : await lookup.FindByCodeAsync(LookupType.Product, productCode, includeInactive: true, ct: ct);
        ViewBag.Product = product;
        if (!ModelState.IsValid)
        {
            // 日付を読めないまま検索すると、期間を指定したつもりで全期間を見てしまう。
            ModelState.Clear();
            ModelState.AddModelError(string.Empty, "期間は、2026-12-01 の形の日付で入力してください。");
            return View(null as InventoryMovementResult);
        }

        if (from is not null && to is not null && from > to)
        {
            ModelState.AddModelError(string.Empty, "期間は、終わりを始まり以降の日付にしてください。");
            return View(null as InventoryMovementResult);
        }

        InventoryMovementResult? result = null;
        if (product is not null)
        {
            result = await service.SearchAsync(new InventoryMovementSearch(product.Id, warehouseId, from, to, order, page), ct);
            ViewBag.Pager = PagerViewModel.From(result!.Rows, new Dictionary<string, string?>
            {
                ["productCode"] = productCode,
                ["warehouseId"] = warehouseId?.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["from"] = from?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                ["to"] = to?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                ["order"] = ((int)order).ToString(System.Globalization.CultureInfo.InvariantCulture),
            });
        }

        return View(result);
    }
}
