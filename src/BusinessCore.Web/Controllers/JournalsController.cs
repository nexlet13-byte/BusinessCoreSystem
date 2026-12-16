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
    /// <summary>仕訳帳の一覧画面を表示する。</summary>
    /// <param name="from">期間の開始日。</param>
    /// <param name="to">期間の終了日。</param>
    /// <param name="searched">検索ボタンから開いたか。</param>
    /// <param name="page">ページ番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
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
            ["from"] = PagerViewModel.DateText(from),
            ["to"] = PagerViewModel.DateText(to),
        });
        return View(result);
    }

    /// <summary>仕訳1件の内容。元帳の画面に重ねて表示する部品を返す。</summary>
    /// <param name="number">仕訳番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>仕訳の内容の部分ビュー。見つからなければ 404。</returns>
    public async Task<IActionResult> Entry(string number, CancellationToken ct)
    {
        var entry = await service.FindByNumberAsync(number, ct);
        return entry is null ? NotFound() : PartialView("_Journal", entry);
    }
}
