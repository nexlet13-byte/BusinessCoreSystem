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
    public async Task<IActionResult> Index(CancellationToken ct) => View(await service.ListAsync(ct));

    [RequirePermission(PermissionFeature.Units, PermissionLevel.Edit)]
    [HttpGet]
    public IActionResult Create() => View("Edit", new LineCategoryInput());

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

    [RequirePermission(PermissionFeature.Units, PermissionLevel.Edit)]
    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        ViewBag.Id = id;
        return View(await service.GetForEditAsync(id, ct));
    }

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

    [RequirePermission(PermissionFeature.Units, PermissionLevel.Cancel)]
    [HttpPost]
    public Task<IActionResult> SetActive(int id, bool active, CancellationToken ct)
        => SetActiveAsync<LineCategory>(activation, id, active, "明細の区分", ct);
}
