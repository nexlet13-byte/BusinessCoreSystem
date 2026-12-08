using BusinessCore.Domain.Masters;
using BusinessCore.Application.Masters;
using BusinessCore.Domain.Permissions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Lookup;
using BusinessCore.Application.Masters.Company;
using BusinessCore.Application.Masters.Customers;
using BusinessCore.Web.Infrastructure;
using BusinessCore.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>得意先マスタ。照会は全員、登録・変更は営業と管理者。</summary>
[RequirePermission(PermissionFeature.Customers, PermissionLevel.View)]
public sealed class CustomersController(CustomerService service, CompanyProfileService company, MasterLookupService lookup, ActivationService activation)
    : AppController
{
    public async Task<IActionResult> Index(string? keyword, bool includeInactive = false, int page = 1, CancellationToken ct = default)
    {
        var result = await service.SearchAsync(new CustomerSearch(keyword, includeInactive, page), ct);
        ViewBag.Keyword = keyword;
        ViewBag.IncludeInactive = includeInactive;
        ViewBag.Pager = PagerViewModel.From(result, new Dictionary<string, string?>
        {
            ["keyword"] = keyword,
            ["includeInactive"] = includeInactive.ToString(),
        });
        return View(result);
    }

    [RequirePermission(PermissionFeature.Customers, PermissionLevel.Edit)]
    [HttpGet]
    public Task<IActionResult> Create(CancellationToken ct) => FormViewAsync(new CustomerInput(), ct);

    [RequirePermission(PermissionFeature.Customers, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Create(CustomerInput input, CancellationToken ct)
    {
        if (!await TryExecuteAsync(() => service.CreateAsync(input, ct)))
        {
            return await FormViewAsync(input, ct);
        }

        SetSuccessMessage($"得意先「{input.Name}」を登録しました。");
        return RedirectToAction(nameof(Index));
    }

    [RequirePermission(PermissionFeature.Customers, PermissionLevel.Edit)]
    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        ViewBag.Id = id;
        return await FormViewAsync(await service.GetForEditAsync(id, ct), ct);
    }

    [RequirePermission(PermissionFeature.Customers, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Edit(int id, CustomerInput input, CancellationToken ct)
    {
        if (!await TryExecuteAsync(() => service.UpdateAsync(id, input, ct)))
        {
            ViewBag.Id = id;
            return await FormViewAsync(input, ct);
        }

        SetSuccessMessage($"得意先「{input.Name}」を更新しました。");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>「指定なし」の選択肢に会社の設定値を表示するため、会社マスタも渡す。</summary>
    private async Task<IActionResult> FormViewAsync(CustomerInput input, CancellationToken ct)
    {
        ViewBag.Company = await company.GetForEditAsync(ct);
        ViewBag.BillingItem = input.BillingCustomerId is { } billingId
            ? (await lookup.GetByIdsAsync(LookupType.Customer, [billingId], ct)).GetValueOrDefault(billingId)
            : null;
        return View(input);
    }

    [RequirePermission(PermissionFeature.Customers, PermissionLevel.Cancel)]
    [HttpPost]
    public Task<IActionResult> SetActive(int id, bool active, CancellationToken ct)
        => SetActiveAsync<Customer>(activation, id, active, "得意先", ct);
}
