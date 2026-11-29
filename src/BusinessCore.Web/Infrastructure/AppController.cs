using BusinessCore.Application.Common;
using BusinessCore.Domain.Common;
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
}
