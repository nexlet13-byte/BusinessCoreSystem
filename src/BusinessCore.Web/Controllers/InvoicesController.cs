using BusinessCore.Domain.Permissions;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Billing;
using BusinessCore.Application.Common;
using BusinessCore.Application.Lookup;
using BusinessCore.Domain.Common;
using BusinessCore.Web.Infrastructure;
using BusinessCore.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>請求締めと請求書。照会は全員、締めと締めの取消は経理と管理者。</summary>
[RequirePermission(PermissionFeature.Invoices, PermissionLevel.View)]
public sealed class InvoicesController(
    InvoiceService service, ClosingService closing, MasterLookupService lookup, TimeProvider timeProvider) : AppController
{
    public async Task<IActionResult> Index(
        string? invoiceNumber, string? customerCode, DateOnly? from, DateOnly? to, int page = 1, CancellationToken ct = default)
    {
        var result = await service.SearchAsync(invoiceNumber, customerCode, from, to, page, ct);
        ViewBag.InvoiceNumber = invoiceNumber;
        ViewBag.From = from;
        ViewBag.To = to;
        await SetCustomerAsync(customerCode, ct);
        ViewBag.Pager = PagerViewModel.From(result, new Dictionary<string, string?>
        {
            ["invoiceNumber"] = invoiceNumber,
            ["customerCode"] = customerCode,
            ["from"] = from?.ToString("yyyy-MM-dd"),
            ["to"] = to?.ToString("yyyy-MM-dd"),
        });
        return View(result);
    }

    public async Task<IActionResult> Details(int id, CancellationToken ct) => View(await service.GetDetailAsync(id, ct));

    [HttpGet]
    public async Task<IActionResult> Pdf(int id, CancellationToken ct)
    {
        try
        {
            var file = await service.CreatePdfAsync(id, ct);
            Response.Headers.ContentDisposition = $"inline; filename={file.FileName}";
            return File(file.Content, "application/pdf");
        }
        catch (DomainException ex)
        {
            TempData["Error"] = ex.Message;
            return RedirectToAction(nameof(Details), new { id });
        }
    }

    /// <summary>締める前の確認。締日を指定すると対象を表示する。</summary>
    [RequirePermission(PermissionFeature.Invoices, PermissionLevel.Edit)]
    [HttpGet]
    public async Task<IActionResult> Closing(DateOnly? closingDate, string? customerCode, CancellationToken ct)
    {
        ViewBag.ClosingDate = closingDate ?? timeProvider.Today();
        await SetCustomerAsync(customerCode, ct);
        IReadOnlyList<ClosingCandidate>? candidates = null;
        if (closingDate is { } date)
        {
            try
            {
                candidates = await closing.PreviewAsync(date, customerCode, ct);
            }
            catch (DomainException ex)
            {
                ModelState.AddModelError(string.Empty, ex.Message);
            }
        }

        return View(candidates);
    }

    [RequirePermission(PermissionFeature.Invoices, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Close(DateOnly closingDate, int[] customerIds, string? customerCode, CancellationToken ct)
    {
        IReadOnlyList<int> created = [];
        if (!await TryExecuteAsync(async () => created = await closing.CloseAsync(closingDate, customerIds, ct)))
        {
            TempData["Error"] = string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));
            return RedirectToAction(nameof(Closing), new { closingDate = closingDate.ToString("yyyy-MM-dd"), customerCode });
        }

        SetSuccessMessage($"締めました。請求書 {created.Count} 件を発行しました。");
        return RedirectToAction(nameof(Closed), new { ids = created });
    }

    /// <summary>締めた直後の結果。作った請求書の一覧と、まとめた PDF を表示する。</summary>
    [HttpGet]
    public async Task<IActionResult> Closed(int[] ids, CancellationToken ct) => View(await service.ListAsync(ids, ct));

    [HttpGet]
    public async Task<IActionResult> BatchPdf(int[] ids, CancellationToken ct)
    {
        try
        {
            var file = await service.CreatePdfAsync(ids, ct);
            Response.Headers.ContentDisposition = $"inline; filename={file.FileName}";
            return File(file.Content, "application/pdf");
        }
        catch (DomainException ex)
        {
            TempData["Error"] = ex.Message;
            return RedirectToAction(nameof(Index));
        }
    }

    [RequirePermission(PermissionFeature.Invoices, PermissionLevel.Cancel)]
    [HttpPost]
    public async Task<IActionResult> Cancel(int id, string rowVersion, CancellationToken ct)
    {
        if (await TryExecuteAsync(() => closing.CancelAsync(id, rowVersion, ct)))
        {
            SetSuccessMessage("締めを取り消しました。売上と入金は未請求に戻りました。");
        }
        else
        {
            TempData["Error"] = string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    private async Task SetCustomerAsync(string? customerCode, CancellationToken ct)
    {
        ViewBag.CustomerCode = customerCode;
        ViewBag.Customer = string.IsNullOrWhiteSpace(customerCode)
            ? null
            : await lookup.FindByCodeAsync(LookupType.Customer, customerCode, includeInactive: true, ct: ct);
    }
}
