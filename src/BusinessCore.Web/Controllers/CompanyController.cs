using BusinessCore.Domain.Permissions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Masters.Company;
using BusinessCore.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>自社情報（請求書の発行者・登録番号・端数処理）。照会と変更は、会社の権限で決める。</summary>
[RequirePermission(PermissionFeature.Company, PermissionLevel.View)]
public sealed class CompanyController(CompanyProfileService service) : AppController
{
    /// <summary>自社情報の編集画面を表示する。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    [HttpGet]
    public async Task<IActionResult> Edit(CancellationToken ct)
    {
        await LoadWarehousesAsync(ct);
        return View(await service.GetForEditAsync(ct));
    }

    /// <summary>自社情報を保存する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.Company, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Edit(CompanyProfileInput input, CancellationToken ct)
    {
        if (!await TryExecuteAsync(() => service.UpdateAsync(input, ct)))
        {
            await LoadWarehousesAsync(ct);
            return View(input);
        }

        SetSuccessMessage("自社情報を更新しました。");
        return RedirectToAction(nameof(Edit));
    }

    /// <summary>既定の倉庫の選択肢を画面に渡す。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task LoadWarehousesAsync(CancellationToken ct)
        => ViewBag.Warehouses = (await service.WarehouseOptionsAsync(ct))
            .Select(w => new Microsoft.AspNetCore.Mvc.Rendering.SelectListItem(w.Label, w.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)))
            .ToList();
}
