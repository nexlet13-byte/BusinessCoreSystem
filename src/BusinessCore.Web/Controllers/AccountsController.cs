using BusinessCore.Domain.Permissions;
using BusinessCore.Application.Accounting;
using BusinessCore.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>勘定科目マスタの照会。</summary>
[RequirePermission(PermissionFeature.Accounts, PermissionLevel.View)]
public sealed class AccountsController(AccountService service) : AppController
{
    public async Task<IActionResult> Index(CancellationToken ct) => View(await service.ListAsync(ct));
}
