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
public sealed class BearerAwareAntiforgeryFilter(IAntiforgery antiforgery) : IAsyncAuthorizationFilter, IAntiforgeryPolicy
{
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
        if (ApiTokenAuthentication.UsesToken(request) || HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method)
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
