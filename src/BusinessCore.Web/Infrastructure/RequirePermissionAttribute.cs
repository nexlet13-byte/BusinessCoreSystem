using BusinessCore.Application.Permissions;
using BusinessCore.Domain.Permissions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace BusinessCore.Web.Infrastructure;

/// <summary>機能の権限（照会・登録/変更・取消）がなければ、アクセス拒否にする。</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class RequirePermissionAttribute(PermissionFeature feature, PermissionLevel level) : Attribute, IAsyncAuthorizationFilter
{
    /// <inheritdoc/>
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var permissions = await context.HttpContext.RequestServices.GetRequiredService<PermissionService>()
            .GetAsync(context.HttpContext.RequestAborted);
        context.HttpContext.Items[PermissionContext.Key] = permissions;
        if (!permissions.Can(feature, level))
        {
            context.Result = new ForbidResult();
        }
    }
}

/// <summary>画面（view）から、ログインユーザーの権限を使うための拡張。</summary>
public static class PermissionContext
{
    /// <summary>権限をリクエストに保持するときのキー。</summary>
    internal const string Key = "UserPermissions";

    /// <summary>リクエストの権限（共通の読み込みフィルターが設定する）。</summary>
    /// <param name="context">HTTP コンテキスト。</param>
    /// <returns>ログインユーザーの権限（読み込まれていなければ権限なし）。</returns>
    public static UserPermissions Permissions(this HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Items[Key] as UserPermissions ?? UserPermissions.Nothing;
    }

    /// <summary>ログインユーザーが機能を操作できるかを返す。</summary>
    /// <param name="context">HTTP コンテキスト。</param>
    /// <param name="feature">機能。</param>
    /// <param name="level">操作。</param>
    /// <returns>操作できれば true。</returns>
    public static bool Can(this HttpContext context, PermissionFeature feature, PermissionLevel level)
        => context.Permissions().Can(feature, level);
}

/// <summary>すべてのリクエストで権限を読み、画面から使えるようにする。</summary>
public sealed class PermissionLoadFilter(PermissionService service) : IAsyncAuthorizationFilter
{
    /// <inheritdoc/>
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.HttpContext.User.Identity?.IsAuthenticated == true)
        {
            context.HttpContext.Items[PermissionContext.Key] = await service.GetAsync(context.HttpContext.RequestAborted);
        }
    }
}
