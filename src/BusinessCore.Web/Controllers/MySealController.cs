using BusinessCore.Application.Masters.Company;
using BusinessCore.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>自分の担当者印。</summary>
public sealed class MySealController(SealService service) : AppController
{
    public async Task<IActionResult> Index(CancellationToken ct) => View(await service.GetMySealImageIdAsync(ct));
}
