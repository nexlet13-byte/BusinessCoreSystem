using BusinessCore.Application.Common;
using BusinessCore.Application.Masters;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Infrastructure;

/// <summary>画面共通の処理。</summary>
public abstract class AppController : Controller
{
    /// <summary>
    /// 業務処理を実行し、業務ルール違反や更新の競合があれば画面のエラーメッセージにする。
    /// </summary>
    /// <returns>成功したら true。</returns>
    protected async Task<bool> TryExecuteAsync(Func<Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (!ModelState.IsValid)
        {
            return false;
        }

        try
        {
            await action();
            return true;
        }
        catch (DomainException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
        }
        catch (ConcurrencyException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
        }

        return false;
    }

    protected void SetSuccessMessage(string message) => TempData["Success"] = message;

    protected void SetErrorMessage(string message) => TempData["Error"] = message;

    /// <summary>マスタを無効にする・有効に戻す（論理削除）。結果は一覧に戻って表示する。</summary>
    protected async Task<IActionResult> SetActiveAsync<T>(ActivationService activation, int id, bool active, string label, CancellationToken ct)
        where T : AuditableEntity, IActivatable
    {
        ArgumentNullException.ThrowIfNull(activation);
        try
        {
            await activation.SetActiveAsync<T>(id, active, ct);
            SetSuccessMessage(active ? $"{label}を有効に戻しました。" : $"{label}を無効にしました。新しい伝票では選べなくなります（過去の伝票は残ります）。");
        }
        catch (Exception ex) when (ex is ConcurrencyException or DomainException)
        {
            SetErrorMessage(ex.Message);
        }

        return RedirectToAction("Index", new { includeInactive = true });
    }
}
