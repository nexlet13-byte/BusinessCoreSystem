using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Billing;
using BusinessCore.Application.Lookup;
using BusinessCore.Domain.Permissions;
using BusinessCore.Web.Infrastructure;
using BusinessCore.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>得意先の開始残高。権限は請求の権限を使う。</summary>
[RequirePermission(PermissionFeature.Invoices, PermissionLevel.View)]
public sealed class OpeningBalancesController(
    OpeningBalanceService service, MasterLookupService lookup, TimeProvider timeProvider) : AppController
{
    /// <summary>取り込むリクエストの大きさの上限（ファイルの上限に、送信の付加情報の分を足す）。</summary>
    private const int ImportRequestLimit = 2 * 1024 * 1024;

    /// <summary>開始残高の一覧画面を表示する。</summary>
    /// <param name="page">ページ番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Index(int page = 1, CancellationToken ct = default)
    {
        var result = await service.SearchAsync(page, ct);
        ViewBag.Pager = PagerViewModel.From(result, new Dictionary<string, string?>());
        return View(result);
    }

    /// <summary>開始残高の登録画面を表示する。切替日は前月末を初期値にする。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    [RequirePermission(PermissionFeature.Invoices, PermissionLevel.Edit)]
    [HttpGet]
    public Task<IActionResult> Create(CancellationToken ct)
    {
        var today = timeProvider.Today();
        var lastMonthEnd = new DateOnly(today.Year, today.Month, 1).AddDays(-1);
        return FormViewAsync(new OpeningBalanceInput { ClosingDate = lastMonthEnd, CutoverDate = lastMonthEnd }, ct);
    }

    /// <summary>開始残高を登録する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.Invoices, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Create(OpeningBalanceInput input, CancellationToken ct)
    {
        if (!await TryExecuteAsync(() => service.CreateAsync(input, ct)))
        {
            return await FormViewAsync(input, ct);
        }

        SetSuccessMessage("開始残高を登録しました。");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>CSV の取り込み画面を表示する。</summary>
    /// <returns>画面。</returns>
    [RequirePermission(PermissionFeature.Invoices, PermissionLevel.Edit)]
    [HttpGet]
    public IActionResult Import() => ImportView(null);

    /// <summary>取り込み用の雛形の CSV を返す。</summary>
    /// <param name="cutoverDate">切替日。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>CSV ファイル。切替日が誤っていれば取り込み画面。</returns>
    [RequirePermission(PermissionFeature.Invoices, PermissionLevel.Edit)]
    [HttpGet]
    public async Task<IActionResult> Template(DateOnly cutoverDate, CancellationToken ct)
    {
        byte[] content = [];
        if (!await TryExecuteAsync(async () => content = await service.TemplateAsync(cutoverDate, ct)))
        {
            return ImportView(null);
        }

        return File(content, "text/csv", $"opening-balances-{cutoverDate:yyyyMMdd}.csv");
    }

    /// <summary>CSV の開始残高を取り込む。</summary>
    /// <param name="file">CSV ファイル。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>成功したら一覧、誤りがあれば取り込み画面。</returns>
    [RequirePermission(PermissionFeature.Invoices, PermissionLevel.Edit)]
    [HttpPost]
    [RequestSizeLimit(ImportRequestLimit)]
    public async Task<IActionResult> Import(IFormFile? file, CancellationToken ct)
    {
        byte[] content = [];
        if (file is not null)
        {
            using var stream = new MemoryStream();
            await file.CopyToAsync(stream, ct);
            content = stream.ToArray();
        }

        OpeningBalanceImportResult? result = null;
        if (!await TryExecuteAsync(async () => result = await service.ImportAsync(content, ct)) || result!.Errors.Count > 0)
        {
            return ImportView(result?.Errors);
        }

        SetSuccessMessage($"{result.Created} 件を登録しました（金額が空の行 {result.Skipped} 件は飛ばしました）。");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>開始残高を取り消す。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧画面。</returns>
    [RequirePermission(PermissionFeature.Invoices, PermissionLevel.Cancel)]
    [HttpPost]
    public async Task<IActionResult> Cancel(int id, string rowVersion, CancellationToken ct)
    {
        if (await TryExecuteAsync(() => service.CancelAsync(id, rowVersion, ct)))
        {
            SetSuccessMessage("開始残高を取り消しました。");
        }
        else
        {
            TempData["Error"] = string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));
        }

        return RedirectToAction(nameof(Index));
    }

    /// <summary>取り込み画面を表示する。</summary>
    /// <param name="errors">取り込めなかった行。なければ null。</param>
    /// <returns>取り込み画面。</returns>
    private ViewResult ImportView(IReadOnlyList<OpeningBalanceImportError>? errors)
    {
        var today = timeProvider.Today();
        ViewBag.CutoverDate = new DateOnly(today.Year, today.Month, 1).AddDays(-1);
        return View("Import", errors);
    }

    /// <summary>選んでいる請求先の名称を添えて、登録画面を表示する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>登録画面。</returns>
    private async Task<IActionResult> FormViewAsync(OpeningBalanceInput input, CancellationToken ct)
    {
        ViewBag.CustomerItem = (await lookup.GetByIdsAsync(LookupType.Customer, [input.CustomerId], ct))
            .GetValueOrDefault(input.CustomerId);
        return View("Create", input);
    }
}
