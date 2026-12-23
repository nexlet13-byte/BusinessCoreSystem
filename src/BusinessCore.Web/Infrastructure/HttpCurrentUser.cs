using BusinessCore.Application.Abstractions;
using System.Security.Claims;
using BusinessCore.Application.Common;

namespace BusinessCore.Web.Infrastructure;

/// <summary>HTTP リクエストから、ログインユーザーの情報を取り出す。</summary>
/// <param name="accessor">HTTP コンテキストの参照元。</param>
public sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    /// <inheritdoc/>
    public string UserName => accessor.HttpContext?.User.Identity?.Name ?? "system";

    /// <inheritdoc/>
    public bool IsAdministrator => accessor.HttpContext?.User.IsInRole(Roles.Admin) == true;

    /// <inheritdoc/>
    public int? ApiClientId => int.TryParse(accessor.HttpContext?.User.FindFirstValue(ApiTokenAuthentication.ApiClientIdClaim), out var id) ? id : null;
}
