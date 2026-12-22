using BusinessCore.Domain.Permissions;
using BusinessCore.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>売上ダッシュボードの画面。中身はブラウザの TypeScript（tools/sales-dashboard）が JSON API を呼んで描く。</summary>
[RequirePermission(PermissionFeature.SalesSlips, PermissionLevel.View)]
public sealed class DashboardController : AppController
{
    /// <summary>ダッシュボードの画面を表示する（TypeScript を読み込む入れ物だけを返す）。</summary>
    /// <returns>画面。</returns>
    public IActionResult Index() => View();
}
