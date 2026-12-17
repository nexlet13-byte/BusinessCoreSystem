using BusinessCore.Application.Masters;
using BusinessCore.Application.Masters.BankAccounts;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Permissions;
using BusinessCore.Web.Infrastructure;
using BusinessCore.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>自社の銀行口座マスタ。権限は入金と同じ（経理が登録・変更する）。</summary>
[RequirePermission(PermissionFeature.Receipts, PermissionLevel.View)]
public sealed class BankAccountsController(BankAccountService service, ActivationService activation) : AppController
{
    /// <summary>口座の一覧画面を表示する。</summary>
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

    /// <summary>口座の登録画面を表示する。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    [RequirePermission(PermissionFeature.Receipts, PermissionLevel.Edit)]
    [HttpGet]
    public async Task<IActionResult> Create(CancellationToken ct) => await FormViewAsync("Create", new BankAccountInput(), ct);

    /// <summary>口座を登録する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.Receipts, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Create(BankAccountInput input, CancellationToken ct)
    {
        if (!await TryExecuteAsync(() => service.CreateAsync(input, ct)))
        {
            return await FormViewAsync("Create", input, ct);
        }

        SetSuccessMessage($"口座「{input.Code}」を登録しました。");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>口座の編集画面を表示する。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    [RequirePermission(PermissionFeature.Receipts, PermissionLevel.Edit)]
    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        ViewBag.Id = id;
        return await FormViewAsync("Edit", await service.GetForEditAsync(id, ct), ct);
    }

    /// <summary>口座を変更する。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.Receipts, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Edit(int id, BankAccountInput input, CancellationToken ct)
    {
        if (!await TryExecuteAsync(() => service.UpdateAsync(id, input, ct)))
        {
            ViewBag.Id = id;
            return await FormViewAsync("Edit", input, ct);
        }

        SetSuccessMessage($"口座「{input.Code}」を更新しました。");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>口座を無効にする、または有効に戻す。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="active">有効にするなら true。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.Receipts, PermissionLevel.Cancel)]
    [HttpPost]
    public Task<IActionResult> SetActive(int id, bool active, CancellationToken ct)
        => SetActiveAsync<BankAccount>(activation, id, active, "口座", ct);

    /// <summary>銀行（支店）の選択肢を用意して、口座の入力画面を表示する。</summary>
    /// <param name="viewName">表示するビュー名。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    private async Task<IActionResult> FormViewAsync(string viewName, BankAccountInput input, CancellationToken ct)
    {
        ViewBag.Branches = await service.BranchOptionsAsync(input.BankBranchId, ct);
        return View(viewName, input);
    }
}
