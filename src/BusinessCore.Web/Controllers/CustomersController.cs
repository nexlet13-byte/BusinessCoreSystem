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
    /// <summary>得意先の一覧画面を表示する。</summary>
    /// <param name="keyword">検索の文字列。</param>
    /// <param name="includeInactive">無効なものも表示するか。</param>
    /// <param name="page">ページ番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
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

    /// <summary>得意先の登録画面を表示する。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    [RequirePermission(PermissionFeature.Customers, PermissionLevel.Edit)]
    [HttpGet]
    public Task<IActionResult> Create(CancellationToken ct) => FormViewAsync(new CustomerInput(), ct);

    /// <summary>得意先を登録する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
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

    /// <summary>得意先の編集画面を表示する。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    [RequirePermission(PermissionFeature.Customers, PermissionLevel.Edit)]
    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        ViewBag.Id = id;
        var input = await service.GetForEditAsync(id, ct);
        ViewBag.BillingImpact = await service.GetBillingChangeImpactAsync(id, ct);
        return await FormViewAsync(input, ct);
    }

    /// <summary>得意先を変更する。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.Customers, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Edit(int id, CustomerInput input, CancellationToken ct)
    {
        if (!await TryExecuteAsync(() => service.UpdateAsync(id, input, ct)))
        {
            ViewBag.Id = id;
            ViewBag.BillingImpact = await service.GetBillingChangeImpactAsync(id, ct);
            return await FormViewAsync(input, ct);
        }

        SetSuccessMessage($"得意先「{input.Name}」を更新しました。");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>「指定なし」の選択肢に会社の設定値を表示するため、会社マスタも渡す。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>得意先の入力画面。</returns>
    private async Task<IActionResult> FormViewAsync(CustomerInput input, CancellationToken ct)
    {
        ViewBag.Company = await company.GetForEditAsync(ct);
        ViewBag.BillingItem = input.BillingCustomerId is { } billingId
            ? (await lookup.GetByIdsAsync(LookupType.Customer, [billingId], ct)).GetValueOrDefault(billingId)
            : null;
        ViewBag.StaffItem = input.StaffEmployeeId is { } staffId
            ? (await lookup.GetByIdsAsync(LookupType.Employee, [staffId], ct)).GetValueOrDefault(staffId)
            : null;
        return View(input);
    }

    /// <summary>得意先を無効にする、または有効に戻す。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="active">有効にするなら true。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.Customers, PermissionLevel.Cancel)]
    [HttpPost]
    public Task<IActionResult> SetActive(int id, bool active, CancellationToken ct)
        => SetActiveAsync<Customer>(activation, id, active, "得意先", ct);
}
