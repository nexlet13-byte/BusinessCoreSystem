using BusinessCore.Domain.Permissions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Inventory;
using BusinessCore.Application.Lookup;
using BusinessCore.Application.Reports;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Sales;
using BusinessCore.Web.Infrastructure;
using BusinessCore.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>出荷・売上。照会は全員、出荷・検収・取消は営業と管理者。</summary>
[RequirePermission(PermissionFeature.SalesSlips, PermissionLevel.View)]
public sealed class SalesSlipsController(
    SalesSlipService service, SalesSlipQueryService queries, ShipmentService shipments, DirectSaleService directSales,
    SalesDetailCsvService detailCsv, DeliveryNoteService deliveryNotes, MasterLookupService lookup, InventoryService inventory)
    : AppController
{
    /// <summary>出荷・売上の一覧画面を表示する。</summary>
    /// <param name="slipNumber">伝票番号。</param>
    /// <param name="orderNumber">受注番号。</param>
    /// <param name="customerCode">得意先コード。</param>
    /// <param name="status">状態。</param>
    /// <param name="from">期間の開始日。</param>
    /// <param name="to">期間の終了日。</param>
    /// <param name="searched">検索ボタンから開いたか。</param>
    /// <param name="page">ページ番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Index(
        string? slipNumber, string? orderNumber, string? customerCode, SalesSlipStatus? status, DateOnly? from, DateOnly? to,
        bool searched = false, int page = 1, CancellationToken ct = default)
    {
        var search = searched
            ? new SalesSlipSearch(slipNumber, orderNumber, customerCode, status, from, to, page)
            : queries.DefaultSearch() with { Page = page };
        var result = await queries.SearchAsync(search, ct);
        ViewBag.Search = search;
        ViewBag.Customer = await lookup.FindCustomerForDisplayAsync(search.CustomerCode, ct);
        ViewBag.Pager = PagerViewModel.From(result, new Dictionary<string, string?>
        {
            ["searched"] = searched ? "true" : null,
            ["slipNumber"] = slipNumber,
            ["orderNumber"] = orderNumber,
            ["customerCode"] = customerCode,
            ["status"] = status?.ToString(),
            ["from"] = PagerViewModel.DateText(from),
            ["to"] = PagerViewModel.DateText(to),
        });
        return View(result);
    }

    /// <summary>売上明細の CSV を返す。売上日の期間で、売上を計上した伝票の明細を1行ずつ出す。</summary>
    /// <param name="from">売上日の開始。</param>
    /// <param name="to">売上日の終了。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>CSV のファイル。入力に誤りがあるときは一覧に戻る。</returns>
    [HttpGet]
    public async Task<IActionResult> Csv(DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        if (from is not { } start || to is not { } end)
        {
            TempData["Error"] = "売上明細CSVの期間（売上日）を入力してください。";
            return RedirectToAction(nameof(Index));
        }

        byte[] file = [];
        if (!await TryExecuteAsync(async () => file = await detailCsv.CreateAsync(start, end, ct)))
        {
            TempData["Error"] = string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));
            return RedirectToAction(nameof(Index));
        }

        return File(file, "text/csv", $"sales-detail-{start:yyyyMMdd}-{end:yyyyMMdd}.csv");
    }

    /// <summary>出荷・売上の詳細画面を表示する。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Details(int id, CancellationToken ct) => View(await queries.GetDetailAsync(id, ct));

    /// <summary>請求前の伝票の訂正。</summary>
    /// <param name="id">伝票の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>訂正画面。</returns>
    [RequirePermission(PermissionFeature.SalesSlips, PermissionLevel.Edit)]
    [HttpGet]
    public async Task<IActionResult> Correct(int id, CancellationToken ct)
    {
        try
        {
            var (detail, input) = await service.PrepareCorrectionAsync(id, ct);
            ViewBag.Detail = detail;
            return View(input);
        }
        catch (DomainException ex)
        {
            TempData["Error"] = ex.Message;
            return RedirectToAction(nameof(Details), new { id });
        }
    }

    /// <summary>訂正を登録する。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.SalesSlips, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Correct(int id, SlipCorrectionInput input, CancellationToken ct)
    {
        var correctedId = 0;
        if (!await TryExecuteAsync(async () => correctedId = await service.CorrectAsync(id, input, ct)))
        {
            ViewBag.Detail = await queries.GetDetailAsync(id, ct);
            return View(input);
        }

        SetSuccessMessage("訂正しました。元の伝票は赤伝で打ち消し、訂正後の伝票を作りました。");
        return RedirectToAction(nameof(Details), new { id = correctedId });
    }

    /// <summary>受注を通さない直接売上。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>直接売上の登録画面。</returns>
    [RequirePermission(PermissionFeature.SalesSlips, PermissionLevel.Edit)]
    [HttpGet]
    public async Task<IActionResult> Direct(CancellationToken ct)
    {
        var input = directSales.NewDirectInput();
        input.WarehouseId = await directSales.DefaultWarehouseIdAsync(ct);
        return await DirectViewAsync(input, ct);
    }

    /// <summary>直接売上を登録する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.SalesSlips, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Direct(DirectSaleInput input, CancellationToken ct)
    {
        RemoveBlankLines(input.Lines, l => l is { ProductId: null, Quantity: null, UnitPrice: null } && string.IsNullOrWhiteSpace(l.ProductName), input);

        var id = 0;
        if (!await TryExecuteAsync(async () => id = await directSales.CreateDirectAsync(input, ct)))
        {
            return await DirectViewAsync(input, ct);
        }

        SetSuccessMessage("直接売上を登録しました。");
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>直接売上の合計と消費税を返す（Ajax）。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>合計と消費税（JSON）。</returns>
    [RequirePermission(PermissionFeature.SalesSlips, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> PreviewDirect(DirectSaleInput input, CancellationToken ct)
    {
        SetDirectViewData();
        return PartialView("_Totals", await directSales.PreviewDirectAsync(input, ct));
    }

    /// <summary>直接売上の画面の選択肢を用意する。</summary>
    private void SetDirectViewData()
    {
        ViewBag.TotalsEditable = true;
        ViewBag.ShowReturnToStock = true;
        ViewBag.TotalsNote = "得意先の現在の設定で計算し、登録した時点の金額で固定します。";
    }

    /// <summary>直接売上の画面を表示する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    private async Task<IActionResult> DirectViewAsync(DirectSaleInput input, CancellationToken ct)
    {
        if (input.Lines.Count == 0)
        {
            input.Lines.Add(new SalesOrderLineInput());
        }

        var productIds = input.Lines.Select(l => l.ProductId).OfType<int>().ToList();
        int[] customerIds = input.CustomerId is { } customerId ? [customerId] : [];
        ViewBag.CustomerItem = (await lookup.GetByIdsAsync(LookupType.Customer, customerIds, ct)).Values.FirstOrDefault();
        ViewBag.StaffItem = input.StaffEmployeeId is { } staffId
            ? (await lookup.GetByIdsAsync(LookupType.Employee, [staffId], ct)).GetValueOrDefault(staffId)
            : null;
        ViewBag.ProductItems = await lookup.GetByIdsAsync(LookupType.Product, productIds, ct);
        ViewBag.LineCategories = await directSales.LineCategoriesAsync(ct);
        ViewBag.Warehouses = await inventory.WarehouseOptionsAsync(activeOnly: true, ct);
        ViewBag.Totals = await directSales.PreviewDirectAsync(input, ct);
        SetDirectViewData();
        return View("Direct", input);
    }

    /// <summary>納品書（控・受領書つき）の PDF。ブラウザで開いて印刷する。</summary>
    /// <param name="id">伝票の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>納品書の PDF。</returns>
    [HttpGet]
    public async Task<IActionResult> DeliveryNote(int id, CancellationToken ct)
    {
        try
        {
            var file = await deliveryNotes.CreateAsync(id, ct);
            Response.Headers.ContentDisposition = $"inline; filename={file.FileName}";
            return File(file.Content, "application/pdf");
        }
        catch (DomainException ex)
        {
            TempData["Error"] = ex.Message;
            return RedirectToAction(nameof(Details), new { id });
        }
    }

    /// <summary>出荷する受注を指定して、出荷の画面を開く。指定がなければ受注番号の入力画面。</summary>
    /// <param name="orderId">受注の Id。</param>
    /// <param name="orderNumber">受注番号（受注の Id の指定がない場合）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>出荷の登録画面、または受注番号の入力画面。</returns>
    [RequirePermission(PermissionFeature.SalesSlips, PermissionLevel.Edit)]
    [HttpGet]
    public async Task<IActionResult> Create(int? orderId, string? orderNumber, CancellationToken ct)
    {
        try
        {
            if (orderId is null && !string.IsNullOrWhiteSpace(orderNumber))
            {
                return RedirectToAction(nameof(Create), new { orderId = await queries.FindOrderIdAsync(orderNumber, ct) });
            }

            if (orderId is null)
            {
                return View("SelectOrder");
            }

            var (source, input) = await shipments.PrepareAsync(orderId.Value, ct);
            return await FormViewAsync(source, input, ct);
        }
        catch (DomainException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
            return View("SelectOrder");
        }
    }

    /// <summary>出荷・売上を登録する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.SalesSlips, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Create(SalesSlipInput input, CancellationToken ct)
    {
        var id = 0;
        if (!await TryExecuteAsync(async () => id = await shipments.CreateAsync(input, ct)))
        {
            return await FormViewAsync(await shipments.GetSourceAsync(input.OrderId, ct), input, ct);
        }

        SetSuccessMessage("出荷を登録しました。");
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>入力中の出荷の合計と消費税（Ajax）。</summary>
    /// <param name="input">入力中の出荷。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>合計と消費税（JSON）。</returns>
    [RequirePermission(PermissionFeature.SalesSlips, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> PreviewTotals(SalesSlipInput input, CancellationToken ct)
    {
        SetTotalsViewData();
        return PartialView("_Totals", await shipments.PreviewAsync(input, ct));
    }

    /// <summary>検収日で売上を計上する。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="date">日付。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.SalesSlips, PermissionLevel.Edit)]
    [HttpPost]
    public Task<IActionResult> Accept(int id, DateOnly? date, string rowVersion, CancellationToken ct)
        => ActAsync(
            id, date, d => service.AcceptAsync(id, d, rowVersion, ct), "検収を登録し、売上を計上しました。");

    /// <summary>伝票を赤伝で取り消す。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="date">日付。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.SalesSlips, PermissionLevel.Cancel)]
    [HttpPost]
    public async Task<IActionResult> Reverse(int id, DateOnly? date, string rowVersion, CancellationToken ct)
    {
        var redId = id;
        return await ActAsync(
            id, date, async d => redId = await service.ReverseAsync(id, d, rowVersion, ct), "赤伝を登録して取り消しました。",
            () => redId);
    }

    /// <summary>請求日を変更する。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="date">日付。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.SalesSlips, PermissionLevel.Edit)]
    [HttpPost]
    public Task<IActionResult> BillingDate(int id, DateOnly? date, string rowVersion, CancellationToken ct)
        => ActAsync(id, date, d => service.ChangeBillingDateAsync(id, d, rowVersion, ct), "請求日を変更しました。");

    /// <summary>未検収の出荷を取り消す。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.SalesSlips, PermissionLevel.Cancel)]
    [HttpPost]
    public async Task<IActionResult> CancelShipment(int id, string rowVersion, CancellationToken ct)
    {
        if (await TryExecuteAsync(() => service.CancelShipmentAsync(id, rowVersion, ct)))
        {
            SetSuccessMessage("出荷を取り消しました。");
        }
        else
        {
            SetErrorFromModelState();
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>日付を指定する操作を実行して、詳細画面に戻る。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="date">日付。</param>
    /// <param name="action">日付を受け取る業務処理。</param>
    /// <param name="message">成功時のメッセージ。</param>
    /// <param name="redirectTo">成功後の移動先の伝票の Id を返す処理。</param>
    /// <returns>画面。</returns>
    private async Task<IActionResult> ActAsync(
        int id, DateOnly? date, Func<DateOnly, Task> action, string message, Func<int>? redirectTo = null)
    {
        if (date is not { } value)
        {
            TempData["Error"] = "日付を入力してください。";
        }
        else if (await TryExecuteAsync(() => action(value)))
        {
            SetSuccessMessage(message);
            return RedirectToAction(nameof(Details), new { id = redirectTo?.Invoke() ?? id });
        }
        else
        {
            SetErrorFromModelState();
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>入力エラーをまとめてエラーメッセージにする。</summary>
    private void SetErrorFromModelState()
        => TempData["Error"] = string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));

    /// <summary>合計欄の表示に使う情報を用意する。</summary>
    private void SetTotalsViewData()
    {
        ViewBag.TotalsEditable = true;
        ViewBag.TotalsNote = "受注した時点の設定で計算します。";
    }

    /// <summary>選択肢を用意して出荷・売上の入力画面を表示する。</summary>
    /// <param name="source">出荷する受注の内容。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    private async Task<IActionResult> FormViewAsync(ShipSource source, SalesSlipInput input, CancellationToken ct)
    {
        ViewBag.Source = source;
        ViewBag.Warehouses = source.HasStockLines ? await inventory.WarehouseOptionsAsync(activeOnly: true, ct) : Array.Empty<WarehouseOption>();
        ViewBag.Totals = await shipments.PreviewAsync(input, ct);
        SetTotalsViewData();
        return View("Create", input);
    }
}
