using BusinessCore.Application.Billing;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Permissions;
using BusinessCore.Web.Infrastructure;
using BusinessCore.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>
/// 未消込の入金。入金消込のバッチが預けた銀行の入金を、人が確かめる。照会は入金の照会、確定と却下は入金の登録の権限。
/// 確定は、入金の登録画面（<see cref="ReceiptsController"/>）に、預かった内容を入れて開く。
/// </summary>
/// <param name="service">未消込の入金の処理。</param>
[RequirePermission(PermissionFeature.Receipts, PermissionLevel.View)]
public sealed class UnmatchedReceiptsController(UnmatchedReceiptService service) : AppController
{
    /// <summary>未消込の入金の一覧画面を表示する。</summary>
    /// <param name="status">状態（既定は、未確定）。「all」ですべて。</param>
    /// <param name="page">ページ番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Index(string? status, int page = 1, CancellationToken ct = default)
    {
        UnmatchedReceiptStatus? filter = status switch
        {
            "all" => null,
            "confirmed" => UnmatchedReceiptStatus.Confirmed,
            "rejected" => UnmatchedReceiptStatus.Rejected,
            _ => UnmatchedReceiptStatus.Pending,
        };
        var result = await service.SearchAsync(filter, page, ct);
        ViewBag.Status = status is "all" or "confirmed" or "rejected" ? status : "pending";
        ViewBag.Pager = PagerViewModel.From(result, new Dictionary<string, string?> { ["status"] = (string?)ViewBag.Status });
        return View(result);
    }

    /// <summary>覚えてある振込名義の一覧を表示する（間違って覚えたものを削除できる）。</summary>
    /// <param name="page">ページ番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Aliases(int page = 1, CancellationToken ct = default)
    {
        var result = await service.AliasesAsync(page, ct);
        ViewBag.Pager = PagerViewModel.From(result, new Dictionary<string, string?>());
        return View(result);
    }

    /// <summary>覚えてある振込名義を削除する。</summary>
    /// <param name="id">振込名義の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧。</returns>
    [RequirePermission(PermissionFeature.Receipts, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> DeleteAlias(int id, CancellationToken ct)
    {
        if (await TryExecuteAsync(() => service.DeleteAliasAsync(id, ct)))
        {
            SetSuccessMessage("振込名義を削除しました。");
        }
        else
        {
            SetErrorMessage(string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage)));
        }

        return RedirectToAction(nameof(Aliases));
    }

    /// <summary>未消込の入金を却下する（入金として登録しない）。</summary>
    /// <param name="id">未消込の入金の Id。</param>
    /// <param name="note">却下の理由。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧。</returns>
    [RequirePermission(PermissionFeature.Receipts, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Reject(int id, string? note, CancellationToken ct)
    {
        if (await TryExecuteAsync(() => service.RejectAsync(id, note, ct)))
        {
            SetSuccessMessage("未消込の入金を却下しました。");
        }
        else
        {
            SetErrorMessage(string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage)));
        }

        return RedirectToAction(nameof(Index));
    }
}
