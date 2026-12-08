using BusinessCore.Application.Permissions;
using BusinessCore.Domain.Permissions;
using BusinessCore.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>権限設定。部署の標準の権限と、社員ごとの上書き（許可・禁止）を設定する。</summary>
[RequirePermission(PermissionFeature.Permissions, PermissionLevel.View)]
public sealed class PermissionsController(PermissionAdminService service) : AppController
{
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        ViewBag.Employees = await service.ListEmployeesAsync(ct);
        return View(await service.ListDepartmentsAsync(ct));
    }

    [HttpGet]
    public async Task<IActionResult> Department(int id, CancellationToken ct) => View(await service.GetDepartmentAsync(id, ct));

    [RequirePermission(PermissionFeature.Permissions, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Department(int id, DepartmentAccessInput input, CancellationToken ct)
    {
        if (!await TryExecuteAsync(() => service.SaveDepartmentAsync(id, input, ct)))
        {
            input.DepartmentName = (await service.GetDepartmentAsync(id, ct)).DepartmentName;
            return View(input);
        }

        SetSuccessMessage("部署の権限を保存しました。");
        return RedirectToAction(nameof(Department), new { id });
    }

    [HttpGet]
    public async Task<IActionResult> Employee(int id, CancellationToken ct) => View(await service.GetEmployeeAsync(id, ct));

    [RequirePermission(PermissionFeature.Permissions, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Employee(int id, EmployeeAccessInput input, CancellationToken ct)
    {
        if (!await TryExecuteAsync(() => service.SaveEmployeeAsync(id, input, ct)))
        {
            // 入力した内容を残したまま、部署の権限と結果の表示を付け直す。
            var current = await service.GetEmployeeAsync(id, ct);
            foreach (var row in current.Rows)
            {
                var posted = input.Rows.LastOrDefault(r => r.Feature == row.Feature);
                (row.View, row.Edit, row.Cancel) = posted is null ? (null, null, null) : (posted.View, posted.Edit, posted.Cancel);
            }

            return View(current);
        }

        SetSuccessMessage("社員の権限を保存しました。");
        return RedirectToAction(nameof(Employee), new { id });
    }
}
