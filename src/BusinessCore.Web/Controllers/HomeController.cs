using System.Diagnostics;
using BusinessCore.Application.Home;
using BusinessCore.Domain.Permissions;
using BusinessCore.Web.Infrastructure;
using BusinessCore.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>ホームの画面。</summary>
/// <param name="dashboard">ダッシュボードの数字を集める処理。</param>
public sealed class HomeController(HomeDashboardService dashboard) : Controller
{
    /// <summary>ホーム画面（業務の状況のダッシュボード）を表示する。権限のある項目だけを集める。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var scope = new HomeDashboardScope(
            Sales: HttpContext.Can(PermissionFeature.SalesSlips, PermissionLevel.View),
            Orders: HttpContext.Can(PermissionFeature.SalesOrders, PermissionLevel.View),
            Invoices: HttpContext.Can(PermissionFeature.Invoices, PermissionLevel.View),
            Closing: HttpContext.Can(PermissionFeature.Invoices, PermissionLevel.Edit),
            Receipts: HttpContext.Can(PermissionFeature.Receipts, PermissionLevel.View),
            Inventory: HttpContext.Can(PermissionFeature.Inventory, PermissionLevel.View),
            ReceiptSchedule: HttpContext.Can(PermissionFeature.PurchaseOrders, PermissionLevel.View));
        return View(await dashboard.BuildAsync(scope, ct));
    }

    /// <summary>エラー画面を表示する。</summary>
    /// <returns>画面。</returns>
    [AllowAnonymous]
    [IgnoreAntiforgeryToken]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
        => View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
}
