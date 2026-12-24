using BusinessCore.Application.Permissions;
using BusinessCore.Domain.Permissions;
using BusinessCore.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>機能ごとの権限（API トークンが持つ権限の1行）。</summary>
/// <param name="Feature">機能の番号。</param>
/// <param name="Name">機能の表示名。</param>
/// <param name="View">照会できる。</param>
/// <param name="Edit">登録・変更できる。</param>
/// <param name="Cancel">取消できる。</param>
public sealed record ApiMeGrant(int Feature, string Name, bool View, bool Edit, bool Cancel);

/// <summary>API トークンの持ち主と権限。</summary>
/// <param name="Name">連携名。</param>
/// <param name="Permissions">許可されている機能（許可のない機能は含まない）。</param>
public sealed record ApiMeModel(string Name, IReadOnlyList<ApiMeGrant> Permissions);

/// <summary>
/// 疎通確認の API。API トークンで接続できるか、どの権限が付いているかを返す（外部のプログラムが、処理を始める前に確かめるために使う）。
/// API トークンの認証だけを受け付け、Cookie のログインでは 401 を返す。どのトークンでも呼べるので、機能の権限は求めない。
/// </summary>
/// <param name="permissions">トークンの権限。</param>
[ApiController]
[Route("api/me")]
[Authorize(AuthenticationSchemes = ApiTokenAuthentication.Scheme)]
public sealed class ApiMeController(PermissionService permissions) : ControllerBase
{
    /// <summary>トークンの持ち主と権限を返す。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>連携名と権限。</returns>
    [HttpGet]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<ApiMeModel>> Get(CancellationToken ct)
    {
        var granted = await permissions.GetAsync(ct);
        var rows = PermissionFeatures.All
            .Select(f => (Feature: f, Set: granted.Of(f)))
            .Where(x => x.Set.View || x.Set.Edit || x.Set.Cancel)
            .Select(x => new ApiMeGrant((int)x.Feature, PermissionFeatures.Label(x.Feature), x.Set.View, x.Set.Edit, x.Set.Cancel))
            .ToList();
        return new ApiMeModel(User.Identity?.Name?[ApiTokenAuthentication.UserNamePrefix.Length..] ?? string.Empty, rows);
    }
}
