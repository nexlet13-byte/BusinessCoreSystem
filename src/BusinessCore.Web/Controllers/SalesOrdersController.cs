using BusinessCore.Domain.Permissions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Inventory;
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
public sealed class SalesOrdersController(
    SalesOrderService service, SalesSlipQueryService slips, MasterLookupService lookup, InventoryService inventory)
    : AppController
{
    /// <summary>受注の一覧画面を表示する。</summary>
    /// <param name="orderNumber">受注番号。</param>
    /// <param name="customerCode">得意先コード。</param>
    /// <param name="status">状態。</param>
    /// <param name="from">期間の開始日。</param>
    /// <param name="to">期間の終了日。</param>
    /// <param name="deliveryName">納入先の名称。</param>
    /// <param name="searched">検索ボタンから開いたか。</param>
    /// <param name="page">ページ番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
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
        ViewBag.Customer = await lookup.FindCustomerForDisplayAsync(search.CustomerCode, ct);
        ViewBag.Pager = PagerViewModel.From(result, new Dictionary<string, string?>
        {
            ["searched"] = searched ? "true" : null,
            ["orderNumber"] = orderNumber,
            ["customerCode"] = customerCode,
            ["deliveryName"] = deliveryName,
            ["status"] = status?.ToString(),
            ["from"] = PagerViewModel.DateText(from),
            ["to"] = PagerViewModel.DateText(to),
        });
        return View(result);
    }

    /// <summary>受注の詳細画面を表示する。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Details(int id, CancellationToken ct)
    {
        var detail = await service.GetDetailAsync(id, ct);
        ViewBag.Slips = await slips.ListByOrderAsync(id, ct);
        return View(detail);
    }

    /// <summary>受注の登録画面を表示する。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    [RequirePermission(PermissionFeature.SalesOrders, PermissionLevel.Edit)]
    [HttpGet]
    public async Task<IActionResult> Create(CancellationToken ct) => await FormViewAsync("Create", await service.NewInputAsync(ct), ct);

    /// <summary>受注を登録する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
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

    /// <summary>受注の編集画面を表示する。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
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

    /// <summary>受注を変更する。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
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

    /// <summary>受注を取り消す。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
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
    /// <param name="id">受注の Id。</param>
    /// <param name="lineNo">行番号。</param>
    /// <param name="restore">失注を取り消すなら true。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>詳細画面への転送。</returns>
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
    /// <param name="input">入力中の受注。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>合計と消費税（JSON）。</returns>
    [RequirePermission(PermissionFeature.SalesOrders, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> PreviewTotals(SalesOrderInput input, CancellationToken ct)
    {
        ViewBag.TotalsEditable = true;
        return PartialView("_Totals", await service.PreviewTotalsAsync(input, ct));
    }

    /// <summary>何も入力していない明細行を取り除いて、入力チェックをやり直す。</summary>
    /// <param name="input">入力内容。</param>
    private void RemoveBlankLines(SalesOrderInput input)
    {
        RemoveBlankLines(input.Lines, l => l is { ProductId: null, Quantity: null, UnitPrice: null } && string.IsNullOrWhiteSpace(l.ProductName), input);
    }

    /// <summary>選択肢を用意して受注の入力画面を表示する。</summary>
    /// <param name="viewName">表示するビュー名。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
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
        var warehouses = (await inventory.WarehouseOptionsAsync(activeOnly: true, ct)).ToList();
        if (input.WarehouseId is { } chosen && warehouses.All(w => w.Id != chosen)
            && (await inventory.WarehouseOptionsAsync(activeOnly: false, ct)).FirstOrDefault(w => w.Id == chosen) is { } inactive)
        {
            // すでに指定している倉庫が無効になっていても、選択肢に残す（黙って「指定なし」にしない）。
            warehouses.Add(inactive with { Label = $"{inactive.Label}（無効）" });
        }

        ViewBag.Warehouses = warehouses;
        ViewBag.LineCategories = await service.LineCategoriesAsync(input.OrderId, ct);
        ViewBag.Totals = await service.PreviewTotalsAsync(input, ct);
        ViewBag.TotalsEditable = true;
        return View(viewName, input);
    }
}
