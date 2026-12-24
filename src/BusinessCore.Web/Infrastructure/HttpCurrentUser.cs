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
    public int? ApiClientId
    {
        get
        {
            // トークンで認証された要求のクレームだけを読む（Cookie のログインに、同じ名前のクレームが紛れても無視する）。
            var user = accessor.HttpContext?.User;
            return user?.Identity?.AuthenticationType == ApiTokenAuthentication.Scheme
                && int.TryParse(user.FindFirstValue(ApiTokenAuthentication.ApiClientIdClaim), out var id)
                ? id
                : null;
        }
    }
}
