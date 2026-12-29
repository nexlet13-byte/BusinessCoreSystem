using BusinessCore.Application.Common;
using BusinessCore.Application.Inventory;
using BusinessCore.Application.Lookup;
using BusinessCore.Application.Purchasing;
using BusinessCore.Domain.Permissions;
using BusinessCore.Domain.Purchasing;
using BusinessCore.Web.Infrastructure;
using BusinessCore.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>仕入返品。照会は入荷の照会権限、登録は登録権限、取消は取消権限。</summary>
[RequirePermission(PermissionFeature.Receivings, PermissionLevel.View)]
public sealed class PurchaseReturnsController(PurchaseReturnService service, InventoryService inventory, MasterLookupService lookup) : AppController
{
    /// <summary>合計の下に出す注意（返品の画面用）。</summary>
    private const string TotalsNote = "暫定の単価で計算した、買掛金から減らす金額です。仕入先の赤伝（請求書）で確定するまでは、この金額で計上します。単価は税抜です。";

    /// <summary>返品の一覧画面を表示する。</summary>
    /// <param name="returnNumber">返品番号。</param>
    /// <param name="supplierCode">仕入先コード。</param>
    /// <param name="status">状態。</param>
    /// <param name="from">期間の開始日。</param>
    /// <param name="to">期間の終了日。</param>
    /// <param name="searched">検索ボタンから開いたか。</param>
    /// <param name="page">ページ番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Index(
        string? returnNumber, string? supplierCode, PurchaseReturnStatus? status, DateOnly? from, DateOnly? to,
        bool searched = false, int page = 1, CancellationToken ct = default)
    {
        var search = searched
            ? new PurchaseReturnSearch(returnNumber, supplierCode, status, from, to, page)
            : service.DefaultSearch() with { Page = page };
        var result = await service.SearchAsync(search, ct);
        ViewBag.Search = search;
        ViewBag.Supplier = string.IsNullOrWhiteSpace(search.SupplierCode)
            ? null
            : await lookup.FindByCodeAsync(LookupType.Supplier, search.SupplierCode, includeInactive: true, ct: ct);
        ViewBag.Pager = PagerViewModel.From(result, new Dictionary<string, string?>
        {
            ["searched"] = searched ? "true" : null,
            ["returnNumber"] = returnNumber,
            ["supplierCode"] = supplierCode,
            ["status"] = status?.ToString(),
            ["from"] = PagerViewModel.DateText(from),
            ["to"] = PagerViewModel.DateText(to),
        });
        return View(result);
    }

    /// <summary>返品の詳細画面を表示する。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Details(int id, CancellationToken ct) => View(await service.GetDetailAsync(id, ct));

    /// <summary>返品の登録画面を表示する。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    [RequirePermission(PermissionFeature.Receivings, PermissionLevel.Edit)]
    [HttpGet]
    public async Task<IActionResult> Create(CancellationToken ct) => await FormViewAsync(await service.NewInputAsync(ct), ct);

    /// <summary>返品を登録する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.Receivings, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Create(PurchaseReturnInput input, CancellationToken ct)
    {
        RemoveBlankLines(input.Lines, l => l is { ProductId: null, Quantity: null, UnitPrice: null }, input);
        var id = 0;
        if (!ModelState.IsValid || !await TryExecuteAsync(async () => id = await service.CreateAsync(input, ct)))
        {
            return await FormViewAsync(input, ct);
        }

        SetSuccessMessage("仕入返品を登録しました。");
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>返品を取り消す。</summary>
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
            SetSuccessMessage("仕入返品を取り消しました。");
        }
        else
        {
            SetErrorMessage(string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage)));
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>入力中の明細の合計と消費税（Ajax）。税計算はサーバー側だけで行う。</summary>
    /// <param name="input">入力中の返品。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>合計と消費税の部分ビュー。</returns>
    [RequirePermission(PermissionFeature.Receivings, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> PreviewTotals(PurchaseReturnInput input, CancellationToken ct)
    {
        ViewBag.TotalsNote = TotalsNote;
        return PartialView("_Totals", await service.PreviewTotalsAsync(input, ct));
    }

    /// <summary>選択肢を用意して返品の入力画面を表示する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    private async Task<IActionResult> FormViewAsync(PurchaseReturnInput input, CancellationToken ct)
    {
        if (input.Lines.Count == 0)
        {
            input.Lines.Add(new PurchaseReturnLineInput());
        }

        int[] supplierIds = input.SupplierId is { } supplierId ? [supplierId] : [];
        ViewBag.SupplierItem = (await lookup.GetByIdsAsync(LookupType.Supplier, supplierIds, ct)).Values.FirstOrDefault();
        var productIds = input.Lines.Where(l => l.ProductId.HasValue).Select(l => l.ProductId!.Value).ToList();
        ViewBag.ProductItems = await lookup.GetByIdsAsync(LookupType.PurchaseProduct, productIds, ct);
        ViewBag.Warehouses = (await inventory.WarehouseOptionsAsync(activeOnly: true, ct)).ToList();
        ViewBag.Totals = await service.PreviewTotalsAsync(input, ct);
        ViewBag.TotalsNote = TotalsNote;
        return View("Create", input);
    }
}
