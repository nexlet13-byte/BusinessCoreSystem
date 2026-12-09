using BusinessCore.Domain.Permissions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Lookup;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Sales;
using BusinessCore.Web.Infrastructure;
using BusinessCore.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>受注。照会は全員、登録・変更・取消は営業と管理者。</summary>
[RequirePermission(PermissionFeature.SalesOrders, PermissionLevel.View)]
public sealed class SalesOrdersController(SalesOrderService service, SalesSlipService slips, MasterLookupService lookup)
    : AppController
{
    public async Task<IActionResult> Index(
        string? orderNumber, string? customerCode, SalesOrderStatus? status, DateOnly? from, DateOnly? to,
        string? deliveryName = null, bool searched = false, int page = 1, CancellationToken ct = default)
    {
        // 検索ボタンを押す前だけ初期値を使う。日付を空にして検索した場合は、期間で絞らない。
        var search = searched
            ? new SalesOrderSearch(orderNumber, customerCode, status, from, to, page, deliveryName)
            : service.DefaultSearch() with { Page = page };
        var result = await service.SearchAsync(search, ct);
        ViewBag.Search = search;
        ViewBag.Customer = string.IsNullOrWhiteSpace(search.CustomerCode)
            ? null
            : await lookup.FindByCodeAsync(LookupType.Customer, search.CustomerCode, includeInactive: true, ct: ct);
        ViewBag.Pager = PagerViewModel.From(result, new Dictionary<string, string?>
        {
            ["searched"] = searched ? "true" : null,
            ["orderNumber"] = orderNumber,
            ["customerCode"] = customerCode,
            ["deliveryName"] = deliveryName,
            ["status"] = status?.ToString(),
            ["from"] = from?.ToString("yyyy-MM-dd"),
            ["to"] = to?.ToString("yyyy-MM-dd"),
        });
        return View(result);
    }

    public async Task<IActionResult> Details(int id, CancellationToken ct)
    {
        var detail = await service.GetDetailAsync(id, ct);
        ViewBag.Slips = await slips.ListByOrderAsync(id, ct);
        return View(detail);
    }

    [RequirePermission(PermissionFeature.SalesOrders, PermissionLevel.Edit)]
    [HttpGet]
    public async Task<IActionResult> Create(CancellationToken ct) => await FormViewAsync("Create", await service.NewInputAsync(ct), ct);

    [RequirePermission(PermissionFeature.SalesOrders, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Create(SalesOrderInput input, CancellationToken ct)
    {
        RemoveBlankLines(input);
        var id = 0;
        if (!await TryExecuteAsync(async () => id = await service.CreateAsync(input, ct)))
        {
            return await FormViewAsync("Create", input, ct);
        }

        SetSuccessMessage("受注を登録しました。");
        return RedirectToAction(nameof(Details), new { id });
    }

    [RequirePermission(PermissionFeature.SalesOrders, PermissionLevel.Edit)]
    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        try
        {
            var (orderNumber, input) = await service.GetForEditAsync(id, ct);
            ViewBag.Id = id;
            ViewBag.OrderNumber = orderNumber;
            return await FormViewAsync("Edit", input, ct);
        }
        catch (DomainException ex)
        {
            TempData["Error"] = ex.Message;
            return RedirectToAction(nameof(Details), new { id });
        }
    }

    [RequirePermission(PermissionFeature.SalesOrders, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Edit(int id, SalesOrderInput input, CancellationToken ct)
    {
        input.OrderId = id;
        RemoveBlankLines(input);
        if (!await TryExecuteAsync(() => service.UpdateAsync(id, input, ct)))
        {
            ViewBag.Id = id;
            ViewBag.OrderNumber = (await service.GetDetailAsync(id, ct)).OrderNumber;
            return await FormViewAsync("Edit", input, ct);
        }

        SetSuccessMessage("受注を更新しました。");
        return RedirectToAction(nameof(Details), new { id });
    }

    [RequirePermission(PermissionFeature.SalesOrders, PermissionLevel.Cancel)]
    [HttpPost]
    public async Task<IActionResult> Cancel(int id, string rowVersion, CancellationToken ct)
    {
        if (await TryExecuteAsync(() => service.CancelAsync(id, rowVersion, ct)))
        {
            SetSuccessMessage("受注を取り消しました。");
        }
        else
        {
            TempData["Error"] = string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));
        }

        return RedirectToAction(nameof(Details), new { id });
    }


    /// <summary>明細の受注残を失注にする、または取り消す。</summary>
    [RequirePermission(PermissionFeature.SalesOrders, PermissionLevel.Cancel)]
    [HttpPost]
    public async Task<IActionResult> Lose(int id, int lineNo, bool restore, string rowVersion, CancellationToken ct)
    {
        if (await TryExecuteAsync(() => service.SetLostAsync(id, lineNo, restore, rowVersion, ct)))
        {
            SetSuccessMessage(restore ? $"{lineNo}行目の失注を取り消しました。" : $"{lineNo}行目の受注残を失注にしました。");
        }
        else
        {
            TempData["Error"] = string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>入力中の明細の合計と消費税（Ajax）。税計算はサーバー側だけで行う。</summary>
    [RequirePermission(PermissionFeature.SalesOrders, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> PreviewTotals(SalesOrderInput input, CancellationToken ct)
    {
        ViewBag.TotalsEditable = true;
        return PartialView("_Totals", await service.PreviewTotalsAsync(input, ct));
    }

    /// <summary>何も入力していない明細行を取り除いて、入力チェックをやり直す。</summary>
    private void RemoveBlankLines(SalesOrderInput input)
    {
        if (input.Lines.RemoveAll(l => l is { ProductId: null, Quantity: null, UnitPrice: null } && string.IsNullOrWhiteSpace(l.ProductName)) > 0)
        {
            RevalidateAfterRemovingLines(input);
        }
    }

    private async Task<IActionResult> FormViewAsync(string viewName, SalesOrderInput input, CancellationToken ct)
    {
        if (input.Lines.Count == 0)
        {
            input.Lines.Add(new SalesOrderLineInput());
        }

        var productIds = input.Lines.Where(l => l.ProductId.HasValue).Select(l => l.ProductId!.Value).ToList();
        ViewBag.DestinationItem = input.DeliveryDestinationId is { } destinationId
            ? (await lookup.GetByIdsAsync(LookupType.Destination, [destinationId], ct)).GetValueOrDefault(destinationId)
            : null;
        ViewBag.StaffItem = input.StaffEmployeeId is { } staffId
            ? (await lookup.GetByIdsAsync(LookupType.Employee, [staffId], ct)).GetValueOrDefault(staffId)
            : null;
        int[] customerIds = input.CustomerId is { } customerId ? [customerId] : [];
        var customers = await lookup.GetByIdsAsync(LookupType.Customer, customerIds, ct);
        ViewBag.CustomerItem = customers.Values.FirstOrDefault();
        ViewBag.ProductItems = await lookup.GetByIdsAsync(LookupType.Product, productIds, ct);
        ViewBag.LineCategories = await service.LineCategoriesAsync(input.OrderId, ct);
        ViewBag.Totals = await service.PreviewTotalsAsync(input, ct);
        ViewBag.TotalsEditable = true;
        return View(viewName, input);
    }
}
