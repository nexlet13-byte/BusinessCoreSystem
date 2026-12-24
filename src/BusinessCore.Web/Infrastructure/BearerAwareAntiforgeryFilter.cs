using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Core.Infrastructure;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace BusinessCore.Web.Infrastructure;

/// <summary>
/// 偽造防止トークンの確認（既定の <c>AutoValidateAntiforgeryToken</c> と同じ動き。GET・HEAD・OPTIONS・TRACE 以外を確認する）を、Bearer（API トークン）の要求だけ省く。
/// Bearer の要求は Cookie に頼らず、<c>Authorization</c> ヘッダーを付けた要求は、ほかのサイトのページからは送れない（CSRF が起きない）。
/// Cookie の要求（画面）は、これまでどおり確認する。省くのは <c>/api</c> への Bearer 付きの要求だけ（<see cref="ApiTokenAuthentication.UsesToken"/>）。
/// 既定のフィルターを包む作りにすると、もとのフィルターが「自分は有効なポリシーではない」と判断して確認を飛ばしてしまうので、確認を自分で行う。
/// </summary>
/// <param name="antiforgery">偽造防止トークンの検証。</param>
public sealed class BearerAwareAntiforgeryFilter(IAntiforgery antiforgery) : IAsyncAuthorizationFilter, IAntiforgeryPolicy, IOrderedFilter
{
    /// <summary>実行の順番。既定の確認と同じ（権限の確認のあとに動く）。</summary>
    public int Order => 1000;

    /// <inheritdoc/>
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        // [IgnoreAntiforgeryToken] など、より近い指定があれば、そちらに従う。
        if (!context.IsEffectivePolicy<IAntiforgeryPolicy>(this))
        {
            return;
        }

        var request = context.HttpContext.Request;
        // Bearer で、実際にトークンで認証できた要求だけ省く（トークンが正しくない要求は、省かずに確認する）。
        if (IsAuthenticatedByToken(context.HttpContext) || HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method)
            || HttpMethods.IsOptions(request.Method) || HttpMethods.IsTrace(request.Method))
        {
            return;
        }

        try
        {
            await antiforgery.ValidateRequestAsync(context.HttpContext);
        }
        catch (AntiforgeryValidationException)
        {
            context.Result = new FailedResult();
        }
    }

    /// <summary>この要求が、<c>/api</c> への Bearer で、トークンの認証を通ったものかを返す。</summary>
    /// <param name="context">HTTP コンテキスト。</param>
    /// <returns>トークンで認証済みなら true。</returns>
    private static bool IsAuthenticatedByToken(HttpContext context)
        => ApiTokenAuthentication.UsesToken(context.Request)
            && context.User.Identity is { IsAuthenticated: true, AuthenticationType: ApiTokenAuthentication.Scheme };

    /// <summary>偽造防止トークンの確認に失敗したときの応答（400）。</summary>
    private sealed class FailedResult : StatusCodeResult, IAntiforgeryValidationFailedResult
    {
        /// <summary>400 で応答する結果を作る。</summary>
        public FailedResult()
            : base(StatusCodes.Status400BadRequest)
        {
        }
    }
}
