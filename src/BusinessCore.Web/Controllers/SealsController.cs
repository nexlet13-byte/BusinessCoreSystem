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

    [RequirePermission(PermissionFeature.Company, PermissionLevel.Edit)]
    [HttpPost]
    [RequestSizeLimit(RequestLimit)]
    public Task<IActionResult> UploadCompany(IFormFile? file, CancellationToken ct)
        => UploadAsync(file, bytes => service.SetCompanySealAsync(bytes, ct), "社印を登録しました。", "Edit", "Company", ct);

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

    [HttpPost]
    [RequestSizeLimit(RequestLimit)]
    public Task<IActionResult> UploadMine(IFormFile? file, CancellationToken ct)
        => UploadAsync(file, bytes => service.SetMySealAsync(bytes, ct), "担当者印を登録しました。", "Index", "MySeal", ct);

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
