using BusinessCore.Domain.Masters;
using BusinessCore.Application.Masters;
using BusinessCore.Domain.Permissions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Lookup;
using BusinessCore.Application.Masters.DeliveryDestinations;
using BusinessCore.Web.Infrastructure;
using BusinessCore.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>納入先マスタ。照会は全員、登録・変更は営業と管理者。</summary>
[RequirePermission(PermissionFeature.Customers, PermissionLevel.View)]
public sealed class DeliveryDestinationsController(DeliveryDestinationService service, MasterLookupService lookup, ActivationService activation) : AppController
{
    public async Task<IActionResult> Index(
        string? keyword, string? customerCode, bool includeInactive = false, int page = 1, CancellationToken ct = default)
    {
        var result = await service.SearchAsync(keyword, customerCode, includeInactive, page, ct);
        ViewBag.Keyword = keyword;
        ViewBag.CustomerCode = customerCode;
        ViewBag.Customer = string.IsNullOrWhiteSpace(customerCode)
            ? null
            : await lookup.FindByCodeAsync(LookupType.Customer, customerCode, includeInactive: true, ct: ct);
        ViewBag.IncludeInactive = includeInactive;
        ViewBag.Pager = PagerViewModel.From(result, new Dictionary<string, string?>
        {
            ["keyword"] = keyword,
            ["customerCode"] = customerCode,
            ["includeInactive"] = includeInactive.ToString(),
        });
        return View(result);
    }

    [RequirePermission(PermissionFeature.Customers, PermissionLevel.Edit)]
    [HttpGet]
    public async Task<IActionResult> Create(CancellationToken ct) => await FormViewAsync("Create", new DeliveryDestinationInput(), ct);

    [RequirePermission(PermissionFeature.Customers, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Create(DeliveryDestinationInput input, CancellationToken ct)
    {
        if (!await TryExecuteAsync(() => service.CreateAsync(input, ct)))
        {
            return await FormViewAsync("Create", input, ct);
        }

        SetSuccessMessage($"納入先「{input.Name}」を登録しました。");
        return RedirectToAction(nameof(Index));
    }

    [RequirePermission(PermissionFeature.Customers, PermissionLevel.Edit)]
    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        ViewBag.Id = id;
        return await FormViewAsync("Edit", await service.GetForEditAsync(id, ct), ct);
    }

    [RequirePermission(PermissionFeature.Customers, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Edit(int id, DeliveryDestinationInput input, CancellationToken ct)
    {
        if (!await TryExecuteAsync(() => service.UpdateAsync(id, input, ct)))
        {
            ViewBag.Id = id;
            return await FormViewAsync("Edit", input, ct);
        }

        SetSuccessMessage($"納入先「{input.Name}」を更新しました。");
        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> FormViewAsync(string viewName, DeliveryDestinationInput input, CancellationToken ct)
    {
        ViewBag.CustomerItem = input.CustomerId is { } id
            ? (await lookup.GetByIdsAsync(LookupType.Customer, [id], ct)).GetValueOrDefault(id)
            : null;
        return View(viewName, input);
    }

    [RequirePermission(PermissionFeature.Customers, PermissionLevel.Cancel)]
    [HttpPost]
    public Task<IActionResult> SetActive(int id, bool active, CancellationToken ct)
        => SetActiveAsync<DeliveryDestination>(activation, id, active, "納入先", ct);
}
