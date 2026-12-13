using BusinessCore.Application.Abstractions;
using BusinessCore.Domain.Masters;
using BusinessCore.Application.Masters;
using BusinessCore.Domain.Permissions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Lookup;
using BusinessCore.Application.Masters.Employees;
using BusinessCore.Web.Infrastructure;
using BusinessCore.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>社員マスタ。権限は部署・社員の権限で決まる（自分の社員レコードは、管理者以外は変更できない）。</summary>
[RequirePermission(PermissionFeature.OrganizationMasters, PermissionLevel.View)]
public sealed class EmployeesController(
    EmployeeService service, MasterLookupService lookup, ActivationService activation, ICurrentUser currentUser) : AppController
{
    /// <summary>社員の一覧画面を表示する。</summary>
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
        ViewBag.Users = (await service.UserOptionsAsync(ct)).ToDictionary(u => u.UserName, u => u.DisplayName);
        ViewBag.Pager = PagerViewModel.From(result, new Dictionary<string, string?>
        {
            ["keyword"] = keyword,
            ["includeInactive"] = includeInactive.ToString(),
        });
        return View(result);
    }

    /// <summary>社員の登録画面を表示する。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    [RequirePermission(PermissionFeature.OrganizationMasters, PermissionLevel.Edit)]
    [HttpGet]
    public async Task<IActionResult> Create(CancellationToken ct) => await FormViewAsync("Create", new EmployeeInput(), ct);

    /// <summary>社員を登録する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.OrganizationMasters, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Create(EmployeeInput input, CancellationToken ct)
    {
        if (!await TryExecuteAsync(() => service.CreateAsync(input, ct)))
        {
            return await FormViewAsync("Create", input, ct);
        }

        SetSuccessMessage($"社員「{input.Name}」を登録しました。");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>社員の編集画面を表示する。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    [RequirePermission(PermissionFeature.OrganizationMasters, PermissionLevel.Edit)]
    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        if (await IsOwnRecordAsync(id, ct))
        {
            return Forbid();
        }

        ViewBag.Id = id;
        return await FormViewAsync("Edit", await service.GetForEditAsync(id, ct), ct);
    }

    /// <summary>社員を変更する。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.OrganizationMasters, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Edit(int id, EmployeeInput input, CancellationToken ct)
    {
        if (await IsOwnRecordAsync(id, ct))
        {
            return Forbid();
        }

        if (!await TryExecuteAsync(() => service.UpdateAsync(id, input, ct)))
        {
            ViewBag.Id = id;
            return await FormViewAsync("Edit", input, ct);
        }

        SetSuccessMessage($"社員「{input.Name}」を更新しました。");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>選択肢を用意して社員の入力画面を表示する。</summary>
    /// <param name="viewName">表示するビュー名。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    private async Task<IActionResult> FormViewAsync(string viewName, EmployeeInput input, CancellationToken ct)
    {
        ViewBag.DepartmentItem = input.DepartmentId is { } id
            ? (await lookup.GetByIdsAsync(LookupType.Department, [id], ct)).GetValueOrDefault(id)
            : null;
        ViewBag.Users = await service.UserOptionsAsync(ct);
        return View(viewName, input);
    }

    /// <summary>社員を無効にする、または有効に戻す。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="active">有効にするなら true。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.OrganizationMasters, PermissionLevel.Cancel)]
    [HttpPost]
    public async Task<IActionResult> SetActive(int id, bool active, CancellationToken ct)
        => await IsOwnRecordAsync(id, ct) ? Forbid() : await SetActiveAsync<Employee>(activation, id, active, "社員", ct);

    /// <summary>自分の社員レコードは、管理者以外は変えられない（自分の部署を変えて、権限を広げることを防ぐ）。</summary>
    /// <param name="id">社員の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>変更できない自分の社員レコードなら true。</returns>
    private async Task<bool> IsOwnRecordAsync(int id, CancellationToken ct)
        => !currentUser.IsAdministrator && await service.IsLinkedToAsync(id, currentUser.UserName, ct);
}
