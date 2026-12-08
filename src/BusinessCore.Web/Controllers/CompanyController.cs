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
    [HttpGet]
    public async Task<IActionResult> Edit(CancellationToken ct) => View(await service.GetForEditAsync(ct));

    [RequirePermission(PermissionFeature.Company, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Edit(CompanyProfileInput input, CancellationToken ct)
    {
        if (!await TryExecuteAsync(() => service.UpdateAsync(input, ct)))
        {
            return View(input);
        }

        SetSuccessMessage("自社情報を更新しました。");
        return RedirectToAction(nameof(Edit));
    }
}
