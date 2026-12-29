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

/// <summary>入荷。照会は入荷の照会権限、登録は登録権限、取消は取消権限。</summary>
[RequirePermission(PermissionFeature.Receivings, PermissionLevel.View)]
public sealed class ReceivingsController(ReceivingService service, InventoryService inventory, MasterLookupService lookup) : AppController
{
    /// <summary>入荷の一覧画面を表示する。</summary>
    /// <param name="receivingNumber">入荷番号。</param>
    /// <param name="supplierCode">仕入先コード。</param>
    /// <param name="status">状態。</param>
    /// <param name="from">期間の開始日。</param>
    /// <param name="to">期間の終了日。</param>
    /// <param name="searched">検索ボタンから開いたか。</param>
    /// <param name="page">ページ番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Index(
        string? receivingNumber, string? supplierCode, ReceivingStatus? status, DateOnly? from, DateOnly? to,
        bool searched = false, int page = 1, CancellationToken ct = default)
    {
        // 検索ボタンを押す前だけ初期値を使う。日付を空にして検索した場合は、期間で絞らない。
        var search = searched
            ? new ReceivingSearch(receivingNumber, supplierCode, status, from, to, page)
            : service.DefaultSearch() with { Page = page };
        var result = await service.SearchAsync(search, ct);
        ViewBag.Search = search;
        ViewBag.Supplier = string.IsNullOrWhiteSpace(search.SupplierCode)
            ? null
            : await lookup.FindByCodeAsync(LookupType.Supplier, search.SupplierCode, includeInactive: true, ct: ct);
        ViewBag.Pager = PagerViewModel.From(result, new Dictionary<string, string?>
        {
            ["searched"] = searched ? "true" : null,
            ["receivingNumber"] = receivingNumber,
            ["supplierCode"] = supplierCode,
            ["status"] = status?.ToString(),
            ["from"] = PagerViewModel.DateText(from),
            ["to"] = PagerViewModel.DateText(to),
        });
        return View(result);
    }

    /// <summary>入荷の詳細画面を表示する。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Details(int id, CancellationToken ct) => View(await service.GetDetailAsync(id, ct));

    /// <summary>入荷の登録画面を表示する。発注を指定すると、その発注の発注残を入れた状態で開く。</summary>
    /// <param name="orderId">発注の Id（発注のない入荷は空）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    [RequirePermission(PermissionFeature.Receivings, PermissionLevel.Edit)]
    [HttpGet]
    public async Task<IActionResult> Create(int? orderId, CancellationToken ct)
    {
        try
        {
            return await FormViewAsync(await service.NewInputAsync(orderId, ct), ct);
        }
        catch (DomainException ex)
        {
            TempData["Error"] = ex.Message;
            return RedirectToAction("Index", "ReceiptSchedule");
        }
    }

    /// <summary>入荷を登録する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.Receivings, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Create(ReceivingInput input, CancellationToken ct)
    {
        RemoveBlankLines(input.Lines, l => l is { PurchaseOrderLineId: null, ProductId: null, Quantity: null, UnitPrice: null }, input);
        var id = 0;
        if (!ModelState.IsValid || !await TryExecuteAsync(async () => id = await service.CreateAsync(input, ct)))
        {
            return await FormViewAsync(input, ct);
        }

        SetSuccessMessage("入荷を登録しました。");
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>入荷を取り消す。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.Receivings, PermissionLevel.Cancel)]
    [HttpPost]
    public async Task<IActionResult> Cancel(int id, string rowVersion, CancellationToken ct)
    {
        if (await TryExecuteAsync(() => service.CancelAsync(id, rowVersion, ct)))
        {
            SetSuccessMessage("入荷を取り消しました。");
        }
        else
        {
            TempData["Error"] = string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>入力中の明細の合計と消費税（Ajax）。税計算はサーバー側だけで行う。</summary>
    /// <param name="input">入力中の入荷。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>合計と消費税の部分ビュー。</returns>
    [RequirePermission(PermissionFeature.Receivings, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> PreviewTotals(ReceivingInput input, CancellationToken ct)
    {
        ViewBag.TotalsNote = TotalsNote;
        return PartialView("_Totals", await service.PreviewTotalsAsync(input, ct));
    }

    /// <summary>合計の下に出す注意（入荷の画面用）。</summary>
    private const string TotalsNote = "合格した数量の暫定の金額です。仕入先の請求書で確定するまでは、この金額で在庫と買掛金に計上します。単価は税抜です。";

    /// <summary>選択肢を用意して入荷の入力画面を表示する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    private async Task<IActionResult> FormViewAsync(ReceivingInput input, CancellationToken ct)
    {
        if (input.Lines.Count == 0)
        {
            input.Lines.Add(new ReceivingLineInput());
        }

        int[] supplierIds = input.SupplierId is { } supplierId ? [supplierId] : [];
        ViewBag.SupplierItem = (await lookup.GetByIdsAsync(LookupType.Supplier, supplierIds, ct)).Values.FirstOrDefault();
        var productIds = input.Lines.Where(l => l.ProductId.HasValue).Select(l => l.ProductId!.Value).ToList();
        ViewBag.ProductItems = await lookup.GetByIdsAsync(LookupType.PurchaseProduct, productIds, ct);
        ViewBag.OrderLabels = await service.OrderLineLabelsAsync(
            input.Lines.Where(l => l.PurchaseOrderLineId.HasValue).Select(l => l.PurchaseOrderLineId!.Value).ToList(), ct);
        // 選べるのは有効な倉庫。発注から入荷するときの倉庫は、発注のあとで無効になっていても残す。
        var warehouses = (await inventory.WarehouseOptionsAsync(activeOnly: true, ct)).ToList();
        if (input.WarehouseId is { } warehouseId && warehouses.All(w => w.Id != warehouseId))
        {
            warehouses.AddRange((await inventory.WarehouseOptionsAsync(activeOnly: false, ct)).Where(w => w.Id == warehouseId));
        }

        ViewBag.Warehouses = warehouses;
        ViewBag.Totals = await service.PreviewTotalsAsync(input, ct);
        ViewBag.TotalsNote = TotalsNote;
        return View("Create", input);
    }
}
