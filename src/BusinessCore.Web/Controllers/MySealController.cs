using BusinessCore.Application.Masters.Company;
using BusinessCore.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>自分の担当者印。</summary>
public sealed class MySealController(SealService service) : AppController
{
    /// <summary>自分の担当者印の画面を表示する。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Index(CancellationToken ct) => View(await service.GetMySealAsync(ct));
}
