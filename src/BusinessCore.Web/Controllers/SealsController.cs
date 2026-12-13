using BusinessCore.Domain.Permissions;
using BusinessCore.Application.Masters.Company;
using BusinessCore.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace BusinessCore.Web.Controllers;

/// <summary>電子印の画像の表示・登録・削除。表示はログインしたユーザーだけ。</summary>
public sealed class SealsController(SealService service, IOptions<DemoOptions> demo) : AppController
{
    private const long RequestLimit = 1024 * 1024;

    /// <summary>印影の画像を返す。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>印影の画像。見つからなければ 404。</returns>
    [HttpGet]
    public async Task<IActionResult> Image(int id, CancellationToken ct)
    {
        var image = await service.GetImageAsync(id, ct);
        if (image is null)
        {
            return NotFound();
        }

        // 中身と違う種類としてブラウザに解釈させない。
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.CacheControl = "private, max-age=3600";
        return File(image.Content, image.ContentType);
    }

    /// <summary>社印を登録する。</summary>
    /// <param name="file">画像ファイル。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.Company, PermissionLevel.Edit)]
    [HttpPost]
    [RequestSizeLimit(RequestLimit)]
    public Task<IActionResult> UploadCompany(IFormFile? file, CancellationToken ct)
        => UploadAsync(file, bytes => service.SetCompanySealAsync(bytes, ct), "社印を登録しました。", "Edit", "Company", ct);

    /// <summary>社印を削除する。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.Company, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> DeleteCompany(CancellationToken ct)
    {
        if (!demo.Value.AllowImageUpload)
        {
            return Forbid();
        }

        await service.DeleteCompanySealAsync(ct);
        SetSuccessMessage("社印を削除しました。");
        return RedirectToAction("Edit", "Company");
    }

    /// <summary>自分の担当者印を登録する。</summary>
    /// <param name="file">画像ファイル。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [HttpPost]
    [RequestSizeLimit(RequestLimit)]
    public Task<IActionResult> UploadMine(IFormFile? file, CancellationToken ct)
        => UploadAsync(file, bytes => service.SetMySealAsync(bytes, ct), "担当者印を登録しました。", "Index", "MySeal", ct);

    /// <summary>自分の担当者印を削除する。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [HttpPost]
    public async Task<IActionResult> DeleteMine(CancellationToken ct)
    {
        if (!demo.Value.AllowImageUpload)
        {
            return Forbid();
        }

        await service.DeleteMySealAsync(ct);
        SetSuccessMessage("担当者印を削除しました。");
        return RedirectToAction("Index", "MySeal");
    }

    /// <summary>画像を確かめて保存し、元の画面に戻る。</summary>
    /// <param name="file">画像ファイル。</param>
    /// <param name="save">画像を保存する処理。</param>
    /// <param name="message">成功時のメッセージ。</param>
    /// <param name="action">戻る画面のアクション名。</param>
    /// <param name="controller">戻る画面のコントローラー名。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    private async Task<IActionResult> UploadAsync(
        IFormFile? file, Func<byte[], Task> save, string message, string action, string controller, CancellationToken ct)
    {
        if (!demo.Value.AllowImageUpload)
        {
            return Forbid();
        }

        byte[] bytes = [];
        if (file is not null)
        {
            using var stream = new MemoryStream();
            await file.CopyToAsync(stream, ct);
            bytes = stream.ToArray();
        }

        if (await TryExecuteAsync(() => save(bytes)))
        {
            SetSuccessMessage(message);
        }
        else
        {
            TempData["Error"] = string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));
        }

        return RedirectToAction(action, controller);
    }
}
