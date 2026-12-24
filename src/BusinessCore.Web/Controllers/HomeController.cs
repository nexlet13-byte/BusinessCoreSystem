using System.Diagnostics;
using BusinessCore.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>ホームの画面。</summary>
public sealed class HomeController : Controller
{
    /// <summary>ホーム画面を表示する。</summary>
    /// <returns>画面。</returns>
    public IActionResult Index() => View();

    /// <summary>エラー画面を表示する。</summary>
    /// <returns>画面。</returns>
    [AllowAnonymous]
    [IgnoreAntiforgeryToken]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
        => View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
}
