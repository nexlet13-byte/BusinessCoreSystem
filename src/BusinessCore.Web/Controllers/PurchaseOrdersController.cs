using BusinessCore.Application.Common;
using BusinessCore.Application.Inventory;
using BusinessCore.Application.Lookup;
using BusinessCore.Application.Purchasing;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Permissions;
using BusinessCore.Domain.Purchasing;
using BusinessCore.Web.Infrastructure;
using BusinessCore.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>発注。照会は発注の照会権限、登録・変更は登録権限、取消は取消権限。</summary>
[RequirePermission(PermissionFeature.PurchaseOrders, PermissionLevel.View)]
public sealed class PurchaseOrdersController(PurchaseOrderService service, InventoryService inventory, MasterLookupService lookup) : AppController
{
    /// <summary>発注の一覧画面を表示する。</summary>
    /// <param name="orderNumber">発注番号。</param>
    /// <param name="supplierCode">仕入先コード。</param>
    /// <param name="status">状態。</param>
    /// <param name="from">期間の開始日。</param>
    /// <param name="to">期間の終了日。</param>
    /// <param name="searched">検索ボタンから開いたか。</param>
    /// <param name="page">ページ番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Index(
        string? orderNumber, string? supplierCode, PurchaseOrderStatus? status, DateOnly? from, DateOnly? to,
        bool searched = false, int page = 1, CancellationToken ct = default)
    {
        // 検索ボタンを押す前だけ初期値を使う。日付を空にして検索した場合は、期間で絞らない。
        var search = searched
            ? new PurchaseOrderSearch(orderNumber, supplierCode, status, from, to, page)
            : service.DefaultSearch() with { Page = page };
        var result = await service.SearchAsync(search, ct);
        ViewBag.Search = search;
        ViewBag.Supplier = string.IsNullOrWhiteSpace(search.SupplierCode)
            ? null
            : await lookup.FindByCodeAsync(LookupType.Supplier, search.SupplierCode, includeInactive: true, ct: ct);
        ViewBag.Pager = PagerViewModel.From(result, new Dictionary<string, string?>
        {
            ["searched"] = searched ? "true" : null,
            ["orderNumber"] = orderNumber,
            ["supplierCode"] = supplierCode,
            ["status"] = status?.ToString(),
            ["from"] = PagerViewModel.DateText(from),
            ["to"] = PagerViewModel.DateText(to),
        });
        return View(result);
    }

    /// <summary>発注の詳細画面を表示する。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Details(int id, CancellationToken ct) => View(await service.GetDetailAsync(id, ct));

    /// <summary>発注の登録画面を表示する。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    [RequirePermission(PermissionFeature.PurchaseOrders, PermissionLevel.Edit)]
    [HttpGet]
    public async Task<IActionResult> Create(CancellationToken ct) => await FormViewAsync("Create", await service.NewInputAsync(ct), ct);

    /// <summary>発注を登録する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.PurchaseOrders, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Create(PurchaseOrderInput input, CancellationToken ct)
    {
        RemoveBlankLines(input);
        var id = 0;
        if (!ModelState.IsValid || !await TryExecuteAsync(async () => id = await service.CreateAsync(input, ct)))
        {
            return await FormViewAsync("Create", input, ct);
        }

        SetSuccessMessage("発注を登録しました。");
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>発注の編集画面を表示する。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    [RequirePermission(PermissionFeature.PurchaseOrders, PermissionLevel.Edit)]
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

    /// <summary>発注を変更する。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.PurchaseOrders, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Edit(int id, PurchaseOrderInput input, CancellationToken ct)
    {
        input.OrderId = id;
        RemoveBlankLines(input);
        if (!ModelState.IsValid || !await TryExecuteAsync(() => service.UpdateAsync(id, input, ct)))
        {
            ViewBag.Id = id;
            ViewBag.OrderNumber = (await service.GetDetailAsync(id, ct)).OrderNumber;
            return await FormViewAsync("Edit", input, ct);
        }

        SetSuccessMessage("発注を更新しました。");
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>発注を取り消す。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.PurchaseOrders, PermissionLevel.Cancel)]
    [HttpPost]
    public async Task<IActionResult> Cancel(int id, string rowVersion, CancellationToken ct)
    {
        if (await TryExecuteAsync(() => service.CancelAsync(id, rowVersion, ct)))
        {
            SetSuccessMessage("発注を取り消しました。");
        }
        else
        {
            TempData["Error"] = string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>発注を打ち切る（残りは入荷しないことにする）。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.PurchaseOrders, PermissionLevel.Cancel)]
    [HttpPost]
    public async Task<IActionResult> Close(int id, string rowVersion, CancellationToken ct)
    {
        if (await TryExecuteAsync(() => service.CloseAsync(id, rowVersion, ct)))
        {
            SetSuccessMessage("発注を打ち切りました。");
        }
        else
        {
            TempData["Error"] = string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>入力中の明細の合計と消費税（Ajax）。税計算はサーバー側だけで行う。</summary>
    /// <param name="input">入力中の発注。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>合計と消費税の部分ビュー。</returns>
    [RequirePermission(PermissionFeature.PurchaseOrders, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> PreviewTotals(PurchaseOrderInput input, CancellationToken ct)
    {
        ViewBag.TotalsNote = TotalsNote;
        return PartialView("_Totals", await service.PreviewTotalsAsync(input, ct));
    }

    /// <summary>合計の下に出す注意（発注の画面用）。</summary>
    private const string TotalsNote = "登録済みの発注は、仕入先を変えない限り、発注した時点の設定で計算します。単価は税抜です。";

    /// <summary>何も入力していない明細行を取り除いて、入力チェックをやり直す。</summary>
    /// <param name="input">入力内容。</param>
    private void RemoveBlankLines(PurchaseOrderInput input)
        => RemoveBlankLines(input.Lines, l => l is { ProductId: null, Quantity: null, UnitPrice: null }, input);

    /// <summary>選択肢を用意して発注の入力画面を表示する。</summary>
    /// <param name="viewName">表示するビュー名。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    private async Task<IActionResult> FormViewAsync(string viewName, PurchaseOrderInput input, CancellationToken ct)
    {
        if (input.Lines.Count == 0)
        {
            input.Lines.Add(new PurchaseOrderLineInput());
        }

        int[] supplierIds = input.SupplierId is { } supplierId ? [supplierId] : [];
        ViewBag.SupplierItem = (await lookup.GetByIdsAsync(LookupType.Supplier, supplierIds, ct)).Values.FirstOrDefault();
        var productIds = input.Lines.Where(l => l.ProductId.HasValue).Select(l => l.ProductId!.Value).ToList();
        ViewBag.ProductItems = await lookup.GetByIdsAsync(LookupType.PurchaseProduct, productIds, ct);
        // 選べるのは有効な倉庫。変更中の発注の、今の倉庫（無効になっていても）は残す。
        var warehouses = (await inventory.WarehouseOptionsAsync(activeOnly: true, ct)).ToList();
        if (input.WarehouseId is { } warehouseId && warehouses.All(w => w.Id != warehouseId))
        {
            warehouses.AddRange((await inventory.WarehouseOptionsAsync(activeOnly: false, ct)).Where(w => w.Id == warehouseId));
        }

        ViewBag.Warehouses = warehouses;
        ViewBag.Totals = await service.PreviewTotalsAsync(input, ct);
        ViewBag.TotalsNote = TotalsNote;
        return View(viewName, input);
    }
}
