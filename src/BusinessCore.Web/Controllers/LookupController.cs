using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Billing;
using BusinessCore.Application.Lookup;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Permissions;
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
        => !CanLookup(LookupType.Customer) ? Forbid() : await balances.GetAsync(customerId, ct) is { } balance ? PartialView("_CustomerBalance", balance) : NotFound();

    /// <summary>換算数量を変えたときの単価（金額の計算はサーバーだけで行う）。</summary>
    [HttpGet]
    public IActionResult ConvertedPrice(decimal price, decimal conversion, decimal newConversion)
    {
        if (!CanLookup(LookupType.Product))
        {
            return Forbid();
        }

        // 数値に読めない値（abc など）や、範囲外・桁あふれの値は 400 にする。
        if (!ModelState.IsValid || price < 0 || conversion <= 0 || newConversion is <= 0 or > ProductUnit.MaxConversion)
        {
            return BadRequest();
        }

        try
        {
            return Json(ProductUnit.ConvertPrice(price, conversion, newConversion));
        }
        catch (ArgumentOutOfRangeException)
        {
            return BadRequest();
        }
    }

    [HttpGet]
    public IActionResult Address(string? postalCode)
        => addresses.Find(postalCode) is { } address ? Json(new { address }) : NotFound();

    [HttpGet]
    public async Task<IActionResult> Search(
        LookupType type, string? keyword, int page = 1, bool includeInactive = false, int? parentId = null,
        CancellationToken ct = default)
        => !CanLookup(type) ? Forbid() : Json(await service.SearchAsync(type, keyword, page, includeInactive, parentId, ct));

    [HttpGet]
    public async Task<IActionResult> ByCode(
        LookupType type, string? code, bool includeInactive = false, int? parentId = null, CancellationToken ct = default)
    {
        if (!CanLookup(type))
        {
            return Forbid();
        }

        var item = await service.FindByCodeAsync(type, code, includeInactive, parentId, ct);
        return item is null ? NotFound() : Json(item);
    }

    /// <summary>その種類のマスタを照会できるか。伝票・入金の入力画面を使える人は、選ぶために検索できる。</summary>
    private bool CanLookup(LookupType type)
    {
        var feature = type switch
        {
            LookupType.Customer or LookupType.Destination => PermissionFeature.Customers,
            LookupType.Product => PermissionFeature.Products,
            LookupType.SalesOrder => PermissionFeature.SalesOrders,
            LookupType.Unit => PermissionFeature.Units,
            _ => PermissionFeature.OrganizationMasters,
        };
        return HttpContext.Can(feature, PermissionLevel.View)
            || HttpContext.Can(PermissionFeature.SalesOrders, PermissionLevel.Edit)
            || HttpContext.Can(PermissionFeature.SalesSlips, PermissionLevel.Edit)
            || HttpContext.Can(PermissionFeature.Receipts, PermissionLevel.Edit)
            || HttpContext.Can(PermissionFeature.Invoices, PermissionLevel.Edit);
    }
}
