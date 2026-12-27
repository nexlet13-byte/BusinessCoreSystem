using BusinessCore.Domain.Permissions;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Billing;
using BusinessCore.Application.Common;
using BusinessCore.Application.Lookup;
using BusinessCore.Domain.Tax;
using BusinessCore.Web.Infrastructure;
using BusinessCore.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>入金。照会は全員、登録と取消は経理と管理者。</summary>
[RequirePermission(PermissionFeature.Receipts, PermissionLevel.View)]
public sealed class ReceiptsController(ReceiptService service, UnmatchedReceiptService unmatched, MasterLookupService lookup, TimeProvider timeProvider) : AppController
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
        ViewBag.Customer = await lookup.FindCustomerForDisplayAsync(customerCode, ct);
        ViewBag.Pager = PagerViewModel.From(result, new Dictionary<string, string?>
        {
            ["searched"] = searched ? "true" : null,
            ["customerCode"] = customerCode,
            ["from"] = PagerViewModel.DateText(from),
            ["to"] = PagerViewModel.DateText(to),
        });
        return View(result);
    }

    /// <summary>入金の詳細画面を表示する。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Details(int id, CancellationToken ct) => View(await service.GetDetailAsync(id, ct));

    /// <summary>入金の登録画面を表示する。未消込の入金の Id を渡すと、その入金を確定する画面（請求先・金額・口座を入れた状態）になる。</summary>
    /// <param name="unmatchedId">確定する未消込の入金の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    [RequirePermission(PermissionFeature.Receipts, PermissionLevel.Edit)]
    [HttpGet]
    public async Task<IActionResult> Create(int? unmatchedId, CancellationToken ct)
    {
        if (unmatchedId is not { } id)
        {
            return await FormViewAsync(new ReceiptInput { ReceiptDate = timeProvider.Today(), Lines = [new ReceiptLineInput()] }, ct);
        }

        ReceiptInput? input = null;
        if (!await TryExecuteAsync(async () => input = (await unmatched.PrepareConfirmAsync(id, ct)).Input))
        {
            TempData["Error"] = string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));
            return RedirectToAction("Index", "UnmatchedReceipts");
        }

        input!.UnmatchedReceiptId = id;
        // 請求先が輸出免税の取引の得意先なら、税区分の初期値を輸出免税にする（画面で請求先を選んだときと同じ）。
        if (input.CustomerId is { } customerId
            && (await lookup.GetByIdsAsync(LookupType.Customer, [customerId], ct)).GetValueOrDefault(customerId)?.IsExportTrade == true)
        {
            foreach (var line in input.Lines)
            {
                line.TaxCategory = TaxCategory.ExportExempt;
            }
        }

        return await FormViewAsync(input, ct);
    }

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
        // 未消込の入金の確定は、登録の前に、確定できる状態か・振込名義が使えるかを確かめる（登録してから断らない）。
        // 送信番号は、画面から送られた値ではなく、預かった送信番号にそろえる（別の預かりの入金にならないように）。
        if (input.UnmatchedReceiptId is { } unmatchedId
            && !await TryExecuteAsync(async () => input.SubmissionToken = await unmatched.EnsureCanConfirmAsync(unmatchedId, input.CustomerId, input.RememberPayerName, ct)))
        {
            return await FormViewAsync(input, ct);
        }

        // 未消込の確定は、同じ送信番号で登録済みの入金があるとき、内容（請求先・入金日・合計）が同じことも確かめる。
        var register = input.UnmatchedReceiptId is not null
            ? async () => id = (await service.RegisterAsync(input, ct)).Id
            : (Func<Task>)(async () => id = await service.CreateAsync(input, ct));
        if (!await TryExecuteAsync(register))
        {
            return await FormViewAsync(input, ct);
        }

        if (input.UnmatchedReceiptId is { } confirmId)
        {
            // 預かった送信番号で登録しているので、ここで止まって再送しても、入金は二重にならない。
            if (!await TryExecuteAsync(() => unmatched.ConfirmAsync(confirmId, id, input.RememberPayerName, ct)))
            {
                TempData["Error"] = "入金は登録しましたが、未消込の入金を確定にできませんでした。未消込の入金の一覧から、もう一度、確定してください。 "
                    + string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));
                return RedirectToAction(nameof(Details), new { id });
            }

            SetSuccessMessage("入金を登録し、未消込の入金を確定しました。");
            return RedirectToAction("Index", "UnmatchedReceipts");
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

        ViewBag.Unmatched = input.UnmatchedReceiptId is { } unmatchedId ? await unmatched.GetAsync(unmatchedId, ct) : null;
        ViewBag.LineCategories = await service.CategoriesAsync(ct);
        ViewBag.BankAccounts = await service.BankAccountOptionsAsync(ct);
        var supplierIds = input.Lines.Select(l => l.SupplierId).OfType<int>().Distinct().ToList();
        ViewBag.SupplierItems = supplierIds.Count == 0
            ? new Dictionary<int, LookupItem>()
            : await lookup.GetByIdsAsync(LookupType.Supplier, supplierIds, ct);
        return View("Create", input);
    }
}
