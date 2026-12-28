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
    MasterLookupService service, IPostalAddressLookup addresses, CustomerBalanceService balances, PaymentDueEstimator dueEstimator) : AppController
{
    /// <summary>入力画面に出す、得意先の取引状況（HTML）。</summary>
    /// <param name="customerId">得意先の Id。</param>
    /// <param name="detail">直近の請求書の内訳も出すか（入金の画面で使う）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>取引状況の部分ビュー。</returns>
    [HttpGet]
    public async Task<IActionResult> Balance(int customerId, bool detail, CancellationToken ct)
    {
        if (!CanLookup(LookupType.Customer))
        {
            return Forbid();
        }

        if (await balances.GetAsync(customerId, ct) is not { } balance)
        {
            return NotFound();
        }

        // 請求書の内訳は、請求か入金を照会できる人だけに出す（得意先を照会できるだけの人には出さない）。
        ViewData["Detail"] = detail
            && (HttpContext.Can(PermissionFeature.Invoices, PermissionLevel.View) || HttpContext.Can(PermissionFeature.Receipts, PermissionLevel.View));
        return PartialView("_CustomerBalance", balance);
    }

    /// <summary>入力中の伝票の、入金予定日の見込み（HTML）。請求日は確定していないので、見込みとして出す。</summary>
    /// <param name="customerId">得意先の Id。</param>
    /// <param name="direct">直接売上の入力か（false は出荷の入力）。</param>
    /// <param name="shipmentDate">出荷日（出荷の入力）。</param>
    /// <param name="deliveryDate">納品日（出荷の入力）。</param>
    /// <param name="issueDate">起票日（出荷の入力）。</param>
    /// <param name="salesDate">売上日（直接売上の入力）。</param>
    /// <param name="billingDate">請求日（空なら計上日）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>入金予定日の見込みの部分ビュー。</returns>
    [HttpGet]
    public async Task<IActionResult> DueDate(
        int customerId, bool direct, DateOnly? shipmentDate, DateOnly? deliveryDate, DateOnly? issueDate, DateOnly? salesDate,
        DateOnly? billingDate, CancellationToken ct)
    {
        if (!CanLookup(LookupType.Customer))
        {
            return Forbid();
        }

        // 極端な日付は、日付の計算で範囲を超えるので受け付けない。
        if (new[] { shipmentDate, deliveryDate, issueDate, salesDate, billingDate }.Any(d => d is { } v && (v.Year < 2000 || v.Year > 2100)))
        {
            return BadRequest();
        }

        var forecast = direct
            ? await dueEstimator.ForDirectSaleAsync(customerId, salesDate, billingDate, ct)
            : await dueEstimator.ForShipmentAsync(customerId, shipmentDate, deliveryDate, issueDate, billingDate, ct);
        return forecast is null ? NotFound() : PartialView("_DueDateForecast", forecast);
    }

    /// <summary>換算数量を変えたときの単価（金額の計算はサーバーだけで行う）。</summary>
    /// <param name="price">いまの単価。</param>
    /// <param name="conversion">いまの換算数量。</param>
    /// <param name="newConversion">新しい換算数量。</param>
    /// <returns>換算後の単価（JSON）。</returns>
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

    /// <summary>郵便番号から住所を返す。</summary>
    /// <param name="postalCode">郵便番号。</param>
    /// <returns>住所（JSON）。</returns>
    [HttpGet]
    public IActionResult Address(string? postalCode)
        => addresses.Find(postalCode) is { } address ? Json(new { address }) : NotFound();

    /// <summary>虫眼鏡の検索結果を返す。</summary>
    /// <param name="type">マスタの種類。</param>
    /// <param name="keyword">検索の文字列。</param>
    /// <param name="page">ページ番号。</param>
    /// <param name="includeInactive">無効なものも表示するか。</param>
    /// <param name="parentId">納入先の場合の得意先の Id。</param>
    /// <param name="outstanding">得意先の場合に、無効な得意先を残っているものがある場合に限る画面。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>検索結果の部分ビュー。</returns>
    [HttpGet]
    public async Task<IActionResult> Search(
        LookupType type, string? keyword, int page = 1, bool includeInactive = false, int? parentId = null,
        OutstandingFor outstanding = OutstandingFor.None, CancellationToken ct = default)
        => !CanLookup(type) ? Forbid() : Json(await service.SearchAsync(type, keyword, page, includeInactive, parentId, outstanding, ct));

    /// <summary>入力したコードに一致するマスタを返す。</summary>
    /// <param name="type">マスタの種類。</param>
    /// <param name="code">コード。</param>
    /// <param name="includeInactive">無効なものも表示するか。</param>
    /// <param name="parentId">納入先の場合の得意先の Id。</param>
    /// <param name="outstanding">得意先の場合に、無効な得意先を残っているものがある場合に限る画面。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一致したマスタ（JSON）。</returns>
    [HttpGet]
    public async Task<IActionResult> ByCode(
        LookupType type, string? code, bool includeInactive = false, int? parentId = null,
        OutstandingFor outstanding = OutstandingFor.None, CancellationToken ct = default)
    {
        if (!CanLookup(type))
        {
            return Forbid();
        }

        var item = await service.FindByCodeAsync(type, code, includeInactive, parentId, outstanding, ct);
        return item is null ? NotFound() : Json(item);
    }

    /// <summary>その種類のマスタを照会できるか。伝票・入金の入力画面を使える人は、選ぶために検索できる。</summary>
    /// <param name="type">マスタの種類。</param>
    /// <returns>照会できれば true。</returns>
    private bool CanLookup(LookupType type)
    {
        var feature = type switch
        {
            LookupType.Customer or LookupType.Destination => PermissionFeature.Customers,
            LookupType.Product => PermissionFeature.Products,
            LookupType.SalesOrder => PermissionFeature.SalesOrders,
            LookupType.Unit => PermissionFeature.Units,
            LookupType.Supplier => PermissionFeature.Suppliers,
            _ => PermissionFeature.OrganizationMasters,
        };
        // 仕入用の商品の検索は原価単価を返すので、売上や在庫の権限では開かない（発注・入荷の入力と、原価の照会だけ）。
        var purchasing = HttpContext.Can(PermissionFeature.PurchaseOrders, PermissionLevel.Edit)
            || HttpContext.Can(PermissionFeature.Receivings, PermissionLevel.Edit);
        if (type is LookupType.PurchaseProduct)
        {
            return purchasing || HttpContext.Can(PermissionFeature.Costs, PermissionLevel.View);
        }

        // 発注・入荷の入力で使うのは、仕入先と商品（単価の換算）だけ。得意先の取引状況などは開かない。
        return HttpContext.Can(feature, PermissionLevel.View)
            || (type is LookupType.Product && HttpContext.Can(PermissionFeature.Inventory, PermissionLevel.View))
            || (purchasing && type is LookupType.Supplier or LookupType.Product or LookupType.Unit)
            || HttpContext.Can(PermissionFeature.SalesOrders, PermissionLevel.Edit)
            || HttpContext.Can(PermissionFeature.SalesSlips, PermissionLevel.Edit)
            || HttpContext.Can(PermissionFeature.Receipts, PermissionLevel.Edit)
            || HttpContext.Can(PermissionFeature.Invoices, PermissionLevel.Edit);
    }
}
