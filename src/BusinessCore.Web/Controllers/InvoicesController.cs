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
    /// <summary>請求書の一覧画面を表示する。</summary>
    /// <param name="invoiceNumber">請求書番号。</param>
    /// <param name="customerCode">得意先コード。</param>
    /// <param name="from">期間の開始日。</param>
    /// <param name="to">期間の終了日。</param>
    /// <param name="page">ページ番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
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

    /// <summary>請求書の詳細画面を表示する。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Details(int id, CancellationToken ct) => View(await service.GetDetailAsync(id, ct));

    /// <summary>請求書の PDF を返す。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>請求書の PDF。</returns>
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
    /// <param name="closingDate">締日。</param>
    /// <param name="customerCodeFrom">得意先コードの開始。</param>
    /// <param name="customerCodeTo">得意先コードの終了。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>締める前の確認画面。</returns>
    [RequirePermission(PermissionFeature.Invoices, PermissionLevel.Edit)]
    [HttpGet]
    public async Task<IActionResult> Closing(DateOnly? closingDate, string? customerCodeFrom, string? customerCodeTo, CancellationToken ct)
    {
        ViewBag.ClosingDate = closingDate ?? timeProvider.Today();
        ViewBag.CustomerCodeFrom = customerCodeFrom;
        ViewBag.CustomerCodeTo = customerCodeTo;
        ViewBag.CustomerFrom = await FindCustomerAsync(customerCodeFrom, ct);
        ViewBag.CustomerTo = await FindCustomerAsync(customerCodeTo, ct);
        IReadOnlyList<ClosingCandidate>? candidates = null;
        if (closingDate is { } date)
        {
            try
            {
                candidates = await closing.PreviewAsync(date, customerCodeFrom, customerCodeTo, ct);
            }
            catch (DomainException ex)
            {
                ModelState.AddModelError(string.Empty, ex.Message);
            }
        }

        return View(candidates);
    }

    /// <summary>選んだ請求先を締める。</summary>
    /// <param name="closingDate">締日。</param>
    /// <param name="customerIds">締める請求先の Id。</param>
    /// <param name="customerCodeFrom">指定していた得意先コードの開始（画面に戻る場合に引き継ぐ）。</param>
    /// <param name="customerCodeTo">指定していた得意先コードの終了。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.Invoices, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Close(DateOnly closingDate, int[] customerIds, string? customerCodeFrom, string? customerCodeTo, CancellationToken ct)
    {
        IReadOnlyList<int> created = [];
        if (!await TryExecuteAsync(async () => created = await closing.CloseAsync(closingDate, customerIds, ct)))
        {
            TempData["Error"] = string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));
            return RedirectToAction(nameof(Closing), new { closingDate = closingDate.ToString("yyyy-MM-dd"), customerCodeFrom, customerCodeTo });
        }

        SetSuccessMessage($"締めました。請求書 {created.Count} 件を発行しました。");
        return RedirectToAction(nameof(Closed), new { ids = created });
    }

    /// <summary>締めた直後の結果。作った請求書の一覧と、まとめた PDF を表示する。</summary>
    /// <param name="ids">作った請求書の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>締めた結果の画面。</returns>
    [HttpGet]
    public async Task<IActionResult> Closed(int[] ids, CancellationToken ct) => View(await service.ListAsync(ids, ct));

    /// <summary>複数の請求書をまとめた PDF を返す。</summary>
    /// <param name="ids">請求書の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>請求書をまとめた PDF。</returns>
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

    /// <summary>請求締めを取り消す。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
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

    /// <summary>検索条件の得意先を画面に渡す。</summary>
    /// <param name="customerCode">得意先コード。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task SetCustomerAsync(string? customerCode, CancellationToken ct)
    {
        ViewBag.CustomerCode = customerCode;
        ViewBag.Customer = await FindCustomerAsync(customerCode, ct);
    }

    /// <summary>得意先コードに一致する得意先を探す（名称の表示用。無効な得意先も対象）。</summary>
    /// <param name="customerCode">得意先コード。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一致した得意先。コードが空、または該当がなければ null。</returns>
    private async Task<LookupItem?> FindCustomerAsync(string? customerCode, CancellationToken ct)
        => string.IsNullOrWhiteSpace(customerCode)
            ? null
            : await lookup.FindByCodeAsync(LookupType.Customer, customerCode, includeInactive: true, ct: ct);
}
