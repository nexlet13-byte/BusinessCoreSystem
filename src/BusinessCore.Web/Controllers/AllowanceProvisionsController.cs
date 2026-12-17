using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Billing;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Permissions;
using BusinessCore.Web.Infrastructure;
using BusinessCore.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>貸倒引当金の設定。権限は請求の権限を使う。</summary>
[RequirePermission(PermissionFeature.Invoices, PermissionLevel.View)]
public sealed class AllowanceProvisionsController(
    AllowanceProvisionService service, AllowanceOpeningBalanceService openings, TimeProvider timeProvider) : AppController
{
    /// <summary>設定の一覧画面を表示する。</summary>
    /// <param name="page">ページ番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Index(int page = 1, CancellationToken ct = default)
    {
        var result = await service.SearchAsync(page, ct);
        ViewBag.Pager = PagerViewModel.From(result, new Dictionary<string, string?>());
        ViewBag.Openings = await openings.ListAsync(ct);
        return View(result);
    }

    /// <summary>開始残高の登録画面を表示する。切替日は売掛金の開始残高の切替日を初期値にする。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    [RequirePermission(PermissionFeature.Invoices, PermissionLevel.Edit)]
    [HttpGet]
    public async Task<IActionResult> Opening(CancellationToken ct)
    {
        // すでに有効な開始残高があるときは、登録画面を開かずに一覧へ戻す（やり直すときは、取り消してから登録する）。
        if ((await openings.ListAsync(ct)).Any(o => o.Status == OpeningBalanceStatus.Active))
        {
            TempData["Error"] = "貸倒引当金の開始残高はすでに登録されています。やり直すときは、取り消してから登録してください。";
            return RedirectToAction(nameof(Index));
        }

        return View(new AllowanceOpeningInput { CutoverDate = await openings.DefaultCutoverDateAsync(ct) });
    }

    /// <summary>開始残高を登録する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>登録したら一覧、入力に誤りがあれば登録画面。</returns>
    [RequirePermission(PermissionFeature.Invoices, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Opening(AllowanceOpeningInput input, CancellationToken ct)
    {
        if (!ModelState.IsValid || !await TryExecuteAsync(() => openings.CreateAsync(input, ct)))
        {
            return View(input);
        }

        SetSuccessMessage("貸倒引当金の開始残高を登録しました。");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>開始残高を取り消す。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧画面。</returns>
    [RequirePermission(PermissionFeature.Invoices, PermissionLevel.Cancel)]
    [HttpPost]
    public async Task<IActionResult> CancelOpening(int id, string rowVersion, CancellationToken ct)
    {
        if (await TryExecuteAsync(() => openings.CancelAsync(id, rowVersion, ct)))
        {
            SetSuccessMessage("貸倒引当金の開始残高を取り消しました。");
        }
        else
        {
            TempData["Error"] = string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));
        }

        return RedirectToAction(nameof(Index));
    }

    /// <summary>設定画面を表示する。対象月末は前月末、率は前回の設定を初期値にする。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    [RequirePermission(PermissionFeature.Invoices, PermissionLevel.Edit)]
    [HttpGet]
    public async Task<IActionResult> Create(CancellationToken ct)
    {
        var today = timeProvider.Today();
        var rates = await service.DefaultRatesAsync(ct);
        var input = new AllowanceProvisionInput
        {
            AsOfDate = new DateOnly(today.Year, today.Month, 1).AddDays(-1),
            RateCurrent = rates.Current,
            RateOneMonth = rates.OneMonth,
            RateTwoMonths = rates.TwoMonths,
            RateThreeMonthsOrMore = rates.ThreeMonthsOrMore,
        };
        return View(input);
    }

    /// <summary>「計算する」では結果を表示し、「設定する」では仕訳を作る。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="confirm">設定するなら true。計算だけなら false。</param>
    /// <param name="expectedAdjustment">画面に表示した差額（設定するときだけ送られる）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>設定したら一覧、計算だけなら結果を載せた設定画面。</returns>
    [RequirePermission(PermissionFeature.Invoices, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Create(AllowanceProvisionInput input, bool confirm, decimal? expectedAdjustment, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return View(input);
        }

        if (confirm)
        {
            if (expectedAdjustment is null)
            {
                // 計算結果を確かめずに設定させない（確認用の値が送られていない）。
                ModelState.AddModelError(string.Empty, "先に「計算する」を押して、内容を確かめてください。");
                return View(input);
            }

            if (!await TryExecuteAsync(() => service.CreateAsync(input, expectedAdjustment, ct)))
            {
                return View(input);
            }

            SetSuccessMessage("貸倒引当金を設定しました。");
            return RedirectToAction(nameof(Index));
        }

        AllowancePreview? preview = null;
        if (await TryExecuteAsync(async () => preview = await service.PreviewAsync(input, ct)))
        {
            ViewBag.Preview = preview;
        }

        return View(input);
    }

    /// <summary>設定を取り消す。</summary>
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
            SetSuccessMessage("貸倒引当金の設定を取り消しました。");
        }
        else
        {
            TempData["Error"] = string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));
        }

        return RedirectToAction(nameof(Index));
    }
}
