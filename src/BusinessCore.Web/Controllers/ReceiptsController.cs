using BusinessCore.Domain.Permissions;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Billing;
using BusinessCore.Application.Common;
using BusinessCore.Application.Lookup;
using BusinessCore.Web.Infrastructure;
using BusinessCore.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>入金。照会は全員、登録と取消は経理と管理者。</summary>
[RequirePermission(PermissionFeature.Receipts, PermissionLevel.View)]
public sealed class ReceiptsController(ReceiptService service, MasterLookupService lookup, TimeProvider timeProvider) : AppController
{
    /// <summary>入金の一覧画面を表示する。</summary>
    /// <param name="customerCode">得意先コード。</param>
    /// <param name="from">期間の開始日。</param>
    /// <param name="to">期間の終了日。</param>
    /// <param name="searched">検索ボタンから開いたか。</param>
    /// <param name="page">ページ番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Index(
        string? customerCode, DateOnly? from, DateOnly? to, bool searched = false, int page = 1, CancellationToken ct = default)
    {
        if (!searched)
        {
            to = timeProvider.Today();
            from = to.Value.AddMonths(-1);
        }

        var result = await service.SearchAsync(customerCode, from, to, page, ct);
        ViewBag.From = from;
        ViewBag.To = to;
        ViewBag.CustomerCode = customerCode;
        ViewBag.Customer = string.IsNullOrWhiteSpace(customerCode)
            ? null
            : await lookup.FindByCodeAsync(LookupType.Customer, customerCode, includeInactive: true, ct: ct);
        ViewBag.Pager = PagerViewModel.From(result, new Dictionary<string, string?>
        {
            ["searched"] = searched ? "true" : null,
            ["customerCode"] = customerCode,
            ["from"] = from?.ToString("yyyy-MM-dd"),
            ["to"] = to?.ToString("yyyy-MM-dd"),
        });
        return View(result);
    }

    /// <summary>入金の詳細画面を表示する。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Details(int id, CancellationToken ct) => View(await service.GetDetailAsync(id, ct));

    /// <summary>入金の登録画面を表示する。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    [RequirePermission(PermissionFeature.Receipts, PermissionLevel.Edit)]
    [HttpGet]
    public Task<IActionResult> Create(CancellationToken ct)
        => FormViewAsync(new ReceiptInput { ReceiptDate = timeProvider.Today(), Lines = [new ReceiptLineInput()] }, ct);

    /// <summary>入金を登録する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.Receipts, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Create(ReceiptInput input, CancellationToken ct)
    {
        // 金額も摘要も入力していない行は取り除く（摘要だけの行は、金額の入力漏れとしてエラーにする）。
        input.Lines.RemoveAll(l => l.Amount is null && string.IsNullOrWhiteSpace(l.Note));
        var id = 0;
        if (!await TryExecuteAsync(async () => id = await service.CreateAsync(input, ct)))
        {
            return await FormViewAsync(input, ct);
        }

        SetSuccessMessage("入金を登録しました。");
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>入金を取り消す。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="date">日付。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.Receipts, PermissionLevel.Cancel)]
    [HttpPost]
    public async Task<IActionResult> Reverse(int id, DateOnly? date, string rowVersion, CancellationToken ct)
    {
        var redId = id;
        if (date is not { } value)
        {
            TempData["Error"] = "日付を入力してください。";
        }
        else if (await TryExecuteAsync(async () => redId = await service.ReverseAsync(id, value, rowVersion, ct)))
        {
            SetSuccessMessage("入金を取り消しました。");
        }
        else
        {
            TempData["Error"] = string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));
        }

        return RedirectToAction(nameof(Details), new { id = redId });
    }

    /// <summary>選択肢を用意して入金の入力画面を表示する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    private async Task<IActionResult> FormViewAsync(ReceiptInput input, CancellationToken ct)
    {
        ViewBag.CustomerItem = input.CustomerId is { } id
            ? (await lookup.GetByIdsAsync(LookupType.Customer, [id], ct)).GetValueOrDefault(id)
            : null;
        if (input.Lines.Count == 0)
        {
            input.Lines.Add(new ReceiptLineInput());
        }

        ViewBag.LineCategories = await service.CategoriesAsync(ct);
        return View("Create", input);
    }
}
