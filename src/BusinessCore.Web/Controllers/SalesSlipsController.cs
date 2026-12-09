using BusinessCore.Domain.Permissions;
using BusinessCore.Application.Common;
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
public sealed class SalesSlipsController(SalesSlipService service, DeliveryNoteService deliveryNotes, MasterLookupService lookup)
    : AppController
{
    public async Task<IActionResult> Index(
        string? slipNumber, string? orderNumber, string? customerCode, SalesSlipStatus? status, DateOnly? from, DateOnly? to,
        bool searched = false, int page = 1, CancellationToken ct = default)
    {
        var search = searched
            ? new SalesSlipSearch(slipNumber, orderNumber, customerCode, status, from, to, page)
            : service.DefaultSearch() with { Page = page };
        var result = await service.SearchAsync(search, ct);
        ViewBag.Search = search;
        ViewBag.Customer = string.IsNullOrWhiteSpace(search.CustomerCode)
            ? null
            : await lookup.FindByCodeAsync(LookupType.Customer, search.CustomerCode, includeInactive: true, ct: ct);
        ViewBag.Pager = PagerViewModel.From(result, new Dictionary<string, string?>
        {
            ["searched"] = searched ? "true" : null,
            ["slipNumber"] = slipNumber,
            ["orderNumber"] = orderNumber,
            ["customerCode"] = customerCode,
            ["status"] = status?.ToString(),
            ["from"] = from?.ToString("yyyy-MM-dd"),
            ["to"] = to?.ToString("yyyy-MM-dd"),
        });
        return View(result);
    }

    public async Task<IActionResult> Details(int id, CancellationToken ct) => View(await service.GetDetailAsync(id, ct));

    /// <summary>請求前の伝票の訂正。</summary>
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

    [RequirePermission(PermissionFeature.SalesSlips, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Correct(int id, SlipCorrectionInput input, CancellationToken ct)
    {
        var correctedId = 0;
        if (!await TryExecuteAsync(async () => correctedId = await service.CorrectAsync(id, input, ct)))
        {
            ViewBag.Detail = await service.GetDetailAsync(id, ct);
            return View(input);
        }

        SetSuccessMessage("訂正しました。元の伝票は赤伝で打ち消し、訂正後の伝票を作りました。");
        return RedirectToAction(nameof(Details), new { id = correctedId });
    }

    /// <summary>受注を通さない直接売上。</summary>
    [RequirePermission(PermissionFeature.SalesSlips, PermissionLevel.Edit)]
    [HttpGet]
    public Task<IActionResult> Direct(CancellationToken ct) => DirectViewAsync(service.NewDirectInput(), ct);

    [RequirePermission(PermissionFeature.SalesSlips, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Direct(DirectSaleInput input, CancellationToken ct)
    {
        if (input.Lines.RemoveAll(l => l is { ProductId: null, Quantity: null, UnitPrice: null } && string.IsNullOrWhiteSpace(l.ProductName)) > 0)
        {
            ModelState.Clear();
            TryValidateModel(input);
        }

        var id = 0;
        if (!await TryExecuteAsync(async () => id = await service.CreateDirectAsync(input, ct)))
        {
            return await DirectViewAsync(input, ct);
        }

        SetSuccessMessage("直接売上を登録しました。");
        return RedirectToAction(nameof(Details), new { id });
    }

    [RequirePermission(PermissionFeature.SalesSlips, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> PreviewDirect(DirectSaleInput input, CancellationToken ct)
    {
        SetDirectViewData();
        return PartialView("_Totals", await service.PreviewDirectAsync(input, ct));
    }

    private void SetDirectViewData()
    {
        ViewBag.TotalsEditable = true;
        ViewBag.TotalsNote = "得意先の現在の設定で計算し、登録した時点の金額で固定します。";
    }

    private async Task<IActionResult> DirectViewAsync(DirectSaleInput input, CancellationToken ct)
    {
        if (input.Lines.Count == 0)
        {
            input.Lines.Add(new SalesOrderLineInput());
        }

        var productIds = input.Lines.Select(l => l.ProductId).OfType<int>().ToList();
        int[] customerIds = input.CustomerId is { } customerId ? [customerId] : [];
        ViewBag.CustomerItem = (await lookup.GetByIdsAsync(LookupType.Customer, customerIds, ct)).Values.FirstOrDefault();
        ViewBag.ProductItems = await lookup.GetByIdsAsync(LookupType.Product, productIds, ct);
        ViewBag.LineCategories = await service.LineCategoriesAsync(ct);
        ViewBag.Totals = await service.PreviewDirectAsync(input, ct);
        SetDirectViewData();
        return View("Direct", input);
    }

    /// <summary>納品書（控・受領書つき）の PDF。ブラウザで開いて印刷する。</summary>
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
    [RequirePermission(PermissionFeature.SalesSlips, PermissionLevel.Edit)]
    [HttpGet]
    public async Task<IActionResult> Create(int? orderId, string? orderNumber, CancellationToken ct)
    {
        try
        {
            if (orderId is null && !string.IsNullOrWhiteSpace(orderNumber))
            {
                return RedirectToAction(nameof(Create), new { orderId = await service.FindOrderIdAsync(orderNumber, ct) });
            }

            if (orderId is null)
            {
                return View("SelectOrder");
            }

            var (source, input) = await service.PrepareAsync(orderId.Value, ct);
            return await FormViewAsync(source, input, ct);
        }
        catch (DomainException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
            return View("SelectOrder");
        }
    }

    [RequirePermission(PermissionFeature.SalesSlips, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Create(SalesSlipInput input, CancellationToken ct)
    {
        var id = 0;
        if (!await TryExecuteAsync(async () => id = await service.CreateAsync(input, ct)))
        {
            return await FormViewAsync(await service.GetSourceAsync(input.OrderId, ct), input, ct);
        }

        SetSuccessMessage("出荷を登録しました。");
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>入力中の出荷の合計と消費税（Ajax）。</summary>
    [RequirePermission(PermissionFeature.SalesSlips, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> PreviewTotals(SalesSlipInput input, CancellationToken ct)
    {
        SetTotalsViewData();
        return PartialView("_Totals", await service.PreviewAsync(input, ct));
    }

    [RequirePermission(PermissionFeature.SalesSlips, PermissionLevel.Edit)]
    [HttpPost]
    public Task<IActionResult> Accept(int id, DateOnly? date, string rowVersion, CancellationToken ct)
        => ActAsync(
            id, date, d => service.AcceptAsync(id, d, rowVersion, ct), "検収を登録し、売上を計上しました。");

    [RequirePermission(PermissionFeature.SalesSlips, PermissionLevel.Cancel)]
    [HttpPost]
    public async Task<IActionResult> Reverse(int id, DateOnly? date, string rowVersion, CancellationToken ct)
    {
        var redId = id;
        return await ActAsync(
            id, date, async d => redId = await service.ReverseAsync(id, d, rowVersion, ct), "赤伝を登録して取り消しました。",
            () => redId);
    }

    [RequirePermission(PermissionFeature.SalesSlips, PermissionLevel.Edit)]
    [HttpPost]
    public Task<IActionResult> BillingDate(int id, DateOnly? date, string rowVersion, CancellationToken ct)
        => ActAsync(id, date, d => service.ChangeBillingDateAsync(id, d, rowVersion, ct), "請求日を変更しました。");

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

    private void SetErrorFromModelState()
        => TempData["Error"] = string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));

    private void SetTotalsViewData()
    {
        ViewBag.TotalsEditable = true;
        ViewBag.TotalsNote = "受注した時点の設定で計算します。";
    }

    private async Task<IActionResult> FormViewAsync(ShipSource source, SalesSlipInput input, CancellationToken ct)
    {
        ViewBag.Source = source;
        ViewBag.Totals = await service.PreviewAsync(input, ct);
        SetTotalsViewData();
        return View("Create", input);
    }
}
