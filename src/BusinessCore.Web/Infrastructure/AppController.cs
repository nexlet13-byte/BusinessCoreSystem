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

    /// <summary>
    /// 何も入力していない明細行を取り除いて、入力の検証をやり直す。
    /// 明細に、形式の違う値（数量に全角の数字など）のエラーがあるときは、その行も「空」に見えるので、取り除かずにエラーを見せる。
    /// </summary>
    protected void RemoveBlankLines<TLine>(List<TLine> lines, Predicate<TLine> isBlank, object model)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(isBlank);
        // 空の欄の「必須」エラーは無視する（空の行を取り除けば消える）。値が入っているのに読めなかった欄だけを見る。
        if (ModelState.Any(e => e.Key.StartsWith("Lines", StringComparison.Ordinal)
            && e.Value?.Errors.Count > 0 && !string.IsNullOrWhiteSpace(e.Value.AttemptedValue)))
        {
            return;
        }

        if (lines.RemoveAll(isBlank) > 0)
        {
            RevalidateAfterRemovingLines(model);
        }
    }

    /// <summary>
    /// 空の明細行を取り除いたあとに、入力の検証をやり直す（行の位置が変わるため、明細のエラーは作り直す）。
    /// 明細以外の項目の、形式の違う値（日付に文字を入れたなど）のエラーは残す。
    /// </summary>
    protected void RevalidateAfterRemovingLines(object model)
    {
        var kept = ModelState
            .Where(e => !e.Key.StartsWith("Lines", StringComparison.Ordinal) && e.Value?.Errors.Count > 0)
            .Select(e => (e.Key, Messages: e.Value!.Errors.Select(x => string.IsNullOrEmpty(x.ErrorMessage) ? "入力が正しくありません。" : x.ErrorMessage).ToList()))
            .ToList();
        ModelState.Clear();
        TryValidateModel(model);
        foreach (var (key, messages) in kept)
        {
            if (ModelState.TryGetValue(key, out var entry) && entry.Errors.Count > 0)
            {
                continue;
            }

            foreach (var message in messages)
            {
                ModelState.AddModelError(key, message);
            }
        }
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
