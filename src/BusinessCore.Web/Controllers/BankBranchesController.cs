using BusinessCore.Application.Masters;
using BusinessCore.Application.Masters.BankBranches;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Permissions;
using BusinessCore.Web.Infrastructure;
using BusinessCore.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>銀行（支店）マスタ。権限は入金と同じ（経理が登録・変更する）。</summary>
[RequirePermission(PermissionFeature.Receipts, PermissionLevel.View)]
public sealed class BankBranchesController(BankBranchService service, ActivationService activation) : AppController
{
    /// <summary>銀行（支店）の一覧画面を表示する。</summary>
    /// <param name="keyword">検索の文字列。</param>
    /// <param name="includeInactive">無効なものも表示するか。</param>
    /// <param name="page">ページ番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Index(string? keyword, bool includeInactive = false, int page = 1, CancellationToken ct = default)
    {
        var result = await service.SearchAsync(keyword, includeInactive, page, ct);
        ViewBag.Keyword = keyword;
        ViewBag.IncludeInactive = includeInactive;
        ViewBag.Pager = PagerViewModel.From(result, new Dictionary<string, string?>
        {
            ["keyword"] = keyword,
            ["includeInactive"] = includeInactive.ToString(),
        });
        return View(result);
    }

    /// <summary>銀行（支店）の登録画面を表示する。</summary>
    /// <returns>画面。</returns>
    [RequirePermission(PermissionFeature.Receipts, PermissionLevel.Edit)]
    [HttpGet]
    public IActionResult Create() => View(new BankBranchInput());

    /// <summary>銀行（支店）を登録する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.Receipts, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Create(BankBranchInput input, CancellationToken ct)
    {
        if (!await TryExecuteAsync(() => service.CreateAsync(input, ct)))
        {
            return View(input);
        }

        SetSuccessMessage($"銀行（支店）「{input.BankName} {input.BranchName}」を登録しました。");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>銀行（支店）の編集画面を表示する。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    [RequirePermission(PermissionFeature.Receipts, PermissionLevel.Edit)]
    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        ViewBag.Id = id;
        return View(await service.GetForEditAsync(id, ct));
    }

    /// <summary>銀行（支店）を変更する。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.Receipts, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Edit(int id, BankBranchInput input, CancellationToken ct)
    {
        if (!await TryExecuteAsync(() => service.UpdateAsync(id, input, ct)))
        {
            ViewBag.Id = id;
            return View(input);
        }

        SetSuccessMessage($"銀行（支店）「{input.BankName} {input.BranchName}」を更新しました。");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>銀行（支店）を無効にする、または有効に戻す。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="active">有効にするなら true。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.Receipts, PermissionLevel.Cancel)]
    [HttpPost]
    public Task<IActionResult> SetActive(int id, bool active, CancellationToken ct)
        => SetActiveAsync<BankBranch>(activation, id, active, "銀行（支店）", ct);
}
