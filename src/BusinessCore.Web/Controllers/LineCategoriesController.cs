using BusinessCore.Domain.Masters;
using BusinessCore.Application.Masters;
using BusinessCore.Domain.Permissions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Masters.LineCategories;
using BusinessCore.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>明細の区分マスタ。照会は全員、登録・変更は管理者。</summary>
[RequirePermission(PermissionFeature.Units, PermissionLevel.View)]
public sealed class LineCategoriesController(LineCategoryService service, ActivationService activation) : AppController
{
    /// <summary>明細の区分の一覧画面を表示する。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Index(CancellationToken ct) => View(await service.ListAsync(ct));

    /// <summary>明細の区分の登録画面を表示する。</summary>
    /// <returns>画面。</returns>
    [RequirePermission(PermissionFeature.Units, PermissionLevel.Edit)]
    [HttpGet]
    public IActionResult Create() => View("Edit", new LineCategoryInput());

    /// <summary>明細の区分を登録する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.Units, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Create(LineCategoryInput input, CancellationToken ct)
    {
        if (!await TryExecuteAsync(() => service.CreateAsync(input, ct)))
        {
            return View("Edit", input);
        }

        SetSuccessMessage($"区分「{input.Name}」を登録しました。");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>明細の区分の編集画面を表示する。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    [RequirePermission(PermissionFeature.Units, PermissionLevel.Edit)]
    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        ViewBag.Id = id;
        return View(await service.GetForEditAsync(id, ct));
    }

    /// <summary>明細の区分を変更する。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.Units, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Edit(int id, LineCategoryInput input, CancellationToken ct)
    {
        if (!await TryExecuteAsync(() => service.UpdateAsync(id, input, ct)))
        {
            ViewBag.Id = id;
            return View(input);
        }

        SetSuccessMessage($"区分「{input.Name}」を更新しました。");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>明細の区分を無効にする、または有効に戻す。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="active">有効にするなら true。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.Units, PermissionLevel.Cancel)]
    [HttpPost]
    public Task<IActionResult> SetActive(int id, bool active, CancellationToken ct)
        => SetActiveAsync<LineCategory>(activation, id, active, "明細の区分", ct);
}
