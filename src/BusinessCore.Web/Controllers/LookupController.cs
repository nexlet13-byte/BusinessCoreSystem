using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Billing;
using BusinessCore.Application.Lookup;
using BusinessCore.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>虫眼鏡の検索（Ajax）。</summary>
public sealed class LookupController(
    MasterLookupService service, IPostalAddressLookup addresses, CustomerBalanceService balances) : AppController
{
    /// <summary>入力画面に出す、得意先の取引状況（HTML）。</summary>
    [HttpGet]
    public async Task<IActionResult> Balance(int customerId, CancellationToken ct)
        => await balances.GetAsync(customerId, ct) is { } balance ? PartialView("_CustomerBalance", balance) : NotFound();

    [HttpGet]
    public IActionResult Address(string? postalCode)
        => addresses.Find(postalCode) is { } address ? Json(new { address }) : NotFound();

    [HttpGet]
    public async Task<IActionResult> Search(
        LookupType type, string? keyword, int page = 1, bool includeInactive = false, int? parentId = null,
        CancellationToken ct = default)
        => Json(await service.SearchAsync(type, keyword, page, includeInactive, parentId, ct));

    [HttpGet]
    public async Task<IActionResult> ByCode(
        LookupType type, string? code, bool includeInactive = false, int? parentId = null, CancellationToken ct = default)
    {
        var item = await service.FindByCodeAsync(type, code, includeInactive, parentId, ct);
        return item is null ? NotFound() : Json(item);
    }
}
