using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;

namespace BusinessCore.Web.Infrastructure;

public sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public string UserName => accessor.HttpContext?.User.Identity?.Name ?? "system";

    public bool IsAdministrator => accessor.HttpContext?.User.IsInRole(Roles.Admin) == true;
}
