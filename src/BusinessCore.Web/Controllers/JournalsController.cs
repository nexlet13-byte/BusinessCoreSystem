using BusinessCore.Domain.Permissions;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Accounting;
using BusinessCore.Web.Infrastructure;
using BusinessCore.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>仕訳帳。仕訳は業務の操作で自動的に作るので、画面は照会だけ。</summary>
[RequirePermission(PermissionFeature.Ledgers, PermissionLevel.View)]
public sealed class JournalsController(JournalService service, TimeProvider timeProvider) : AppController
{
    public async Task<IActionResult> Index(
        DateOnly? from, DateOnly? to, bool searched = false, int page = 1, CancellationToken ct = default)
    {
        if (!searched)
        {
            to = timeProvider.Today();
            from = to.Value.AddMonths(-1);
        }

        var result = await service.SearchAsync(from, to, page, ct);
        ViewBag.From = from;
        ViewBag.To = to;
        ViewBag.Pager = PagerViewModel.From(result, new Dictionary<string, string?>
        {
            ["searched"] = searched ? "true" : null,
            ["from"] = from?.ToString("yyyy-MM-dd"),
            ["to"] = to?.ToString("yyyy-MM-dd"),
        });
        return View(result);
    }

    /// <summary>仕訳1件の内容。元帳の画面に重ねて表示する部品を返す。</summary>
    public async Task<IActionResult> Entry(string number, CancellationToken ct)
    {
        var entry = await service.FindByNumberAsync(number, ct);
        return entry is null ? NotFound() : PartialView("_Journal", entry);
    }
}
