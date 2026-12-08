using BusinessCore.Domain.Masters;
using BusinessCore.Application.Masters;
using BusinessCore.Domain.Permissions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Lookup;
using BusinessCore.Application.Masters.Products;
using BusinessCore.Web.Infrastructure;
using BusinessCore.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>商品マスタ。照会は全員、登録・変更は営業と管理者。</summary>
[RequirePermission(PermissionFeature.Products, PermissionLevel.View)]
public sealed class ProductsController(ProductService service, MasterLookupService lookup, ActivationService activation) : AppController
{
    public async Task<IActionResult> Index(string? keyword, bool includeInactive = false, int page = 1, CancellationToken ct = default)
    {
        var result = await service.SearchAsync(new ProductSearch(keyword, includeInactive, page), ct);
        ViewBag.Keyword = keyword;
        ViewBag.IncludeInactive = includeInactive;
        ViewBag.Pager = PagerViewModel.From(result, new Dictionary<string, string?>
        {
            ["keyword"] = keyword,
            ["includeInactive"] = includeInactive.ToString(),
        });
        return View(result);
    }

    [RequirePermission(PermissionFeature.Products, PermissionLevel.Edit)]
    [HttpGet]
    public async Task<IActionResult> Create(CancellationToken ct) => await FormViewAsync("Create", new ProductInput(), ct);

    [RequirePermission(PermissionFeature.Products, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Create(ProductInput input, CancellationToken ct)
    {
        if (!await TryExecuteAsync(() => service.CreateAsync(input, ct)))
        {
            return await FormViewAsync("Create", input, ct);
        }

        SetSuccessMessage($"商品「{input.Name}」を登録しました。");
        return RedirectToAction(nameof(Index));
    }

    [RequirePermission(PermissionFeature.Products, PermissionLevel.Edit)]
    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        ViewBag.Id = id;
        return await FormViewAsync("Edit", await service.GetForEditAsync(id, ct), ct);
    }

    [RequirePermission(PermissionFeature.Products, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Edit(int id, ProductInput input, CancellationToken ct)
    {
        if (!await TryExecuteAsync(() => service.UpdateAsync(id, input, ct)))
        {
            ViewBag.Id = id;
            return await FormViewAsync("Edit", input, ct);
        }

        SetSuccessMessage($"商品「{input.Name}」を更新しました。");
        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> FormViewAsync(string viewName, ProductInput input, CancellationToken ct)
    {
        var unitIds = input.Units.Select(u => u.UnitId).Append(input.UnitId).OfType<int>().Distinct().ToList();
        var units = await lookup.GetByIdsAsync(LookupType.Unit, unitIds, ct);
        ViewBag.UnitItem = input.UnitId is { } unitId ? units.GetValueOrDefault(unitId) : null;
        ViewBag.UnitItems = units;
        return View(viewName, input);
    }

    [RequirePermission(PermissionFeature.Products, PermissionLevel.Cancel)]
    [HttpPost]
    public Task<IActionResult> SetActive(int id, bool active, CancellationToken ct)
        => SetActiveAsync<Product>(activation, id, active, "商品", ct);
}
