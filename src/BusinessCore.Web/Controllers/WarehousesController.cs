using BusinessCore.Application.Masters;
using BusinessCore.Application.Masters.Warehouses;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Permissions;
using BusinessCore.Web.Infrastructure;
using BusinessCore.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>倉庫マスタ。</summary>
[RequirePermission(PermissionFeature.Warehouses, PermissionLevel.View)]
public sealed class WarehousesController(WarehouseService service, ActivationService activation) : AppController
{
    /// <summary>倉庫の一覧画面を表示する。</summary>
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

    /// <summary>倉庫の登録画面を表示する。</summary>
    /// <returns>画面。</returns>
    [RequirePermission(PermissionFeature.Warehouses, PermissionLevel.Edit)]
    [HttpGet]
    public IActionResult Create() => View(new WarehouseInput());

    /// <summary>倉庫を登録する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.Warehouses, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Create(WarehouseInput input, CancellationToken ct)
    {
        if (!await TryExecuteAsync(() => service.CreateAsync(input, ct)))
        {
            return View(input);
        }

        SetSuccessMessage($"倉庫「{input.Name}」を登録しました。");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>倉庫の編集画面を表示する。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    [RequirePermission(PermissionFeature.Warehouses, PermissionLevel.Edit)]
    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        ViewBag.Id = id;
        return View(await service.GetForEditAsync(id, ct));
    }

    /// <summary>倉庫を変更する。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.Warehouses, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Edit(int id, WarehouseInput input, CancellationToken ct)
    {
        if (!await TryExecuteAsync(() => service.UpdateAsync(id, input, ct)))
        {
            ViewBag.Id = id;
            return View(input);
        }

        SetSuccessMessage($"倉庫「{input.Name}」を更新しました。");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>倉庫を無効にする、または有効に戻す。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="active">有効にするなら true。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.Warehouses, PermissionLevel.Cancel)]
    [HttpPost]
    public Task<IActionResult> SetActive(int id, bool active, CancellationToken ct)
        => SetActiveAsync<Warehouse>(activation, id, active, "倉庫", ct);
}
