using BusinessCore.Application.Inventory;
using BusinessCore.Application.Lookup;
using BusinessCore.Application.Purchasing;
using BusinessCore.Domain.Permissions;
using BusinessCore.Web.Infrastructure;
using BusinessCore.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>入荷予定（発注残のある明細を、納期の順に見る）。発注の照会権限で見られる。</summary>
[RequirePermission(PermissionFeature.PurchaseOrders, PermissionLevel.View)]
public sealed class ReceiptScheduleController(PurchaseOrderService service, InventoryService inventory, MasterLookupService lookup) : AppController
{
    /// <summary>入荷予定の一覧を表示する。</summary>
    /// <param name="supplierCode">仕入先コード。</param>
    /// <param name="warehouseId">入荷先の倉庫の Id。</param>
    /// <param name="to">納期の終わり。</param>
    /// <param name="page">ページ番号。</param>
    /// <param name="from">納期の始まり。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Index(string? supplierCode, int? warehouseId, DateOnly? to, int page = 1, DateOnly? from = null, CancellationToken ct = default)
    {
        var search = new ReceiptScheduleSearch(supplierCode, warehouseId, to, page, from);
        var result = await service.ScheduleAsync(search, ct);
        ViewBag.Search = search;
        ViewBag.Supplier = string.IsNullOrWhiteSpace(supplierCode)
            ? null
            : await lookup.FindByCodeAsync(LookupType.Supplier, supplierCode, includeInactive: true, ct: ct);
        ViewBag.Warehouses = await inventory.WarehouseOptionsAsync(activeOnly: false, ct);
        ViewBag.Pager = PagerViewModel.From(result, new Dictionary<string, string?>
        {
            ["supplierCode"] = supplierCode,
            ["warehouseId"] = warehouseId?.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["to"] = PagerViewModel.DateText(to),
            ["from"] = PagerViewModel.DateText(from),
        });
        return View(result);
    }
}
