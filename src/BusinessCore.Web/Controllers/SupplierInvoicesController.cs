using BusinessCore.Application.Common;
using BusinessCore.Application.Lookup;
using BusinessCore.Application.Purchasing;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Permissions;
using BusinessCore.Domain.Purchasing;
using BusinessCore.Web.Infrastructure;
using BusinessCore.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>仕入先の請求書（仕入の確定）。照会は仕入の照会権限、登録は登録権限、取消は取消権限。</summary>
[RequirePermission(PermissionFeature.Purchases, PermissionLevel.View)]
public sealed class SupplierInvoicesController(SupplierInvoiceService service, MasterLookupService lookup) : AppController
{
    /// <summary>入力欄の最低限の行数（入荷に結びつかない行）。</summary>
    private const int FreeLineRows = 5;

    /// <summary>請求書の一覧画面を表示する。</summary>
    /// <param name="invoiceNumber">社内番号。</param>
    /// <param name="supplierInvoiceNumber">仕入先の請求書番号。</param>
    /// <param name="supplierCode">仕入先コード。</param>
    /// <param name="status">状態。</param>
    /// <param name="from">請求日の開始。</param>
    /// <param name="to">請求日の終了。</param>
    /// <param name="searched">検索ボタンから開いたか。</param>
    /// <param name="page">ページ番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Index(
        string? invoiceNumber, string? supplierInvoiceNumber, string? supplierCode, SupplierInvoiceStatus? status, DateOnly? from, DateOnly? to,
        bool searched = false, int page = 1, CancellationToken ct = default)
    {
        var search = searched
            ? new SupplierInvoiceSearch(invoiceNumber, supplierInvoiceNumber, supplierCode, status, from, to, page)
            : service.DefaultSearch() with { Page = page };
        var result = await service.SearchAsync(search, ct);
        ViewBag.Search = search;
        ViewBag.Supplier = string.IsNullOrWhiteSpace(search.SupplierCode)
            ? null
            : await lookup.FindByCodeAsync(LookupType.Supplier, search.SupplierCode, includeInactive: true, ct: ct);
        ViewBag.Pager = PagerViewModel.From(result, new Dictionary<string, string?>
        {
            ["searched"] = searched ? "true" : null,
            ["invoiceNumber"] = invoiceNumber,
            ["supplierInvoiceNumber"] = supplierInvoiceNumber,
            ["supplierCode"] = supplierCode,
            ["status"] = status?.ToString(),
            ["from"] = PagerViewModel.DateText(from),
            ["to"] = PagerViewModel.DateText(to),
        });
        return View(result);
    }

    /// <summary>請求書の詳細画面を表示する。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Details(int id, CancellationToken ct) => View(await service.GetDetailAsync(id, ct));

    /// <summary>未仕入の入荷・返品（請求書で仕入を確定していないもの）の一覧画面を表示する。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Unpurchased(CancellationToken ct)
    {
        ViewBag.Returns = await service.UnpurchasedReturnsAsync(null, ct);
        return View(await service.UnpurchasedAsync(null, ct));
    }

    /// <summary>請求書の登録画面を表示する。仕入先の未仕入の入荷を、すべて選んだ状態で開く。</summary>
    /// <param name="supplierId">仕入先の Id。</param>
    /// <param name="supplierCode">仕入先コード（Id の代わり。入荷のない請求書を登録するときに使う）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    [RequirePermission(PermissionFeature.Purchases, PermissionLevel.Edit)]
    [HttpGet]
    public async Task<IActionResult> Create(int? supplierId, string? supplierCode, CancellationToken ct)
    {
        if (supplierId is null && !string.IsNullOrWhiteSpace(supplierCode))
        {
            supplierId = (await lookup.FindByCodeAsync(LookupType.Supplier, supplierCode, ct: ct))?.Id;
            if (supplierId is null)
            {
                SetErrorMessage("仕入先コードに一致する仕入先がありません。");
            }
        }

        if (supplierId is null)
        {
            return RedirectToAction(nameof(Unpurchased));
        }

        try
        {
            var (input, _, _) = await service.NewInputAsync(supplierId.Value, ct);
            return await FormViewAsync(input, ct);
        }
        catch (NotFoundException)
        {
            SetErrorMessage("仕入先が見つかりません。");
            return RedirectToAction(nameof(Unpurchased));
        }
    }

    /// <summary>請求書を登録して、仕入を確定する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.Purchases, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Create(SupplierInvoiceInput input, CancellationToken ct)
    {
        input.FreeLines.RemoveAll(l => l.IsBlank);
        var id = 0;
        if (!ModelState.IsValid || !await TryExecuteAsync(async () => id = await service.CreateAsync(input, ct)))
        {
            return await FormViewAsync(input, ct);
        }

        SetSuccessMessage("仕入を確定しました。");
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>入力した内容で、合計と消費税を計算し直して、登録せずに同じ画面を表示する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    [RequirePermission(PermissionFeature.Purchases, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Recalculate(SupplierInvoiceInput input, CancellationToken ct)
    {
        input.FreeLines.RemoveAll(l => l.IsBlank);
        ModelState.Clear();
        return await FormViewAsync(input, ct);
    }

    /// <summary>請求書を取り消す（仕入の確定を戻す）。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.Purchases, PermissionLevel.Cancel)]
    [HttpPost]
    public async Task<IActionResult> Cancel(int id, string rowVersion, CancellationToken ct)
    {
        if (await TryExecuteAsync(() => service.CancelAsync(id, rowVersion, ct)))
        {
            SetSuccessMessage("請求書を取り消しました。入荷・返品は未仕入に戻りました。");
        }
        else
        {
            SetErrorMessage(string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage)));
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>選択肢を用意して請求書の入力画面を表示する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    private async Task<IActionResult> FormViewAsync(SupplierInvoiceInput input, CancellationToken ct)
    {
        while (input.FreeLines.Count < FreeLineRows)
        {
            input.FreeLines.Add(new InvoiceFreeLineInput());
        }

        var supplierId = input.SupplierId ?? 0;
        ViewBag.Supplier = (await lookup.GetByIdsAsync(LookupType.Supplier, [supplierId], ct)).Values.FirstOrDefault();
        ViewBag.Candidates = await service.UnpurchasedAsync(supplierId, ct);
        ViewBag.ReturnCandidates = await service.UnpurchasedReturnsAsync(supplierId, ct);
        ViewBag.Accounts = await service.ExpenseAccountsAsync(ct);
        ViewBag.Totals = await service.PreviewTotalsAsync(input, ct);
        ViewBag.TotalsEditable = true;
        ViewBag.TotalsNote = "請求書に書かれた消費税額が、税率ごとの自動計算と違うときだけ入力します（空欄は自動計算）。単価と金額は税抜です。";
        return View("Create", input);
    }
}
