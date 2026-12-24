using System.Security.Claims;
using System.Text.Encodings.Web;
using BusinessCore.Application.Integration;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace BusinessCore.Web.Infrastructure;

/// <summary>
/// API トークン（Bearer）の認証。外部のプログラム（夜間バッチなど）が、ログイン画面を通らずに <c>/api</c> を呼ぶための方式。
/// 画面（Cookie）とは分け、<c>/api</c> への Bearer 付きの要求だけをこの方式にする。トークンでは画面に入れない。
/// </summary>
public static class ApiTokenAuthentication
{
    /// <summary>API トークンの認証方式の名前。</summary>
    public const string Scheme = "ApiToken";

    /// <summary>要求を見て、Cookie かトークンかを選ぶ方式の名前（既定の認証方式）。</summary>
    public const string SelectorScheme = "ApiTokenOrCookie";

    /// <summary>連携用アカウントの Id を入れるクレームの種類。</summary>
    public const string ApiClientIdClaim = "api_client_id";

    /// <summary>連携用アカウントの表示名（監査項目の記録）の先頭に付ける印。</summary>
    public const string UserNamePrefix = "api:";

    /// <summary>この要求が、API トークンの認証を使うか（<c>/api</c> への、Bearer 付きの要求か）を返す。</summary>
    /// <param name="request">HTTP 要求。</param>
    /// <returns>トークンの認証を使うなら true。</returns>
    public static bool UsesToken(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
            && request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>認証方式を登録する。Cookie（Identity）の認証方式は、この呼び出しより前に登録されていること。</summary>
    /// <param name="services">サービスの登録先。</param>
    /// <returns>続けて登録できるように、引数の services を返す。</returns>
    public static IServiceCollection AddApiTokenAuthentication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services
            .AddAuthentication(options =>
            {
                // Identity が既定にした Cookie の方式を、要求ごとに選ぶ方式に置き換える（ログイン・ログアウトは Identity の方式を明示して呼ぶので影響しない）。
                options.DefaultAuthenticateScheme = SelectorScheme;
                options.DefaultChallengeScheme = SelectorScheme;
                options.DefaultForbidScheme = SelectorScheme;
            })
            .AddScheme<AuthenticationSchemeOptions, ApiTokenAuthenticationHandler>(Scheme, null)
            .AddPolicyScheme(SelectorScheme, null, options =>
                options.ForwardDefaultSelector = context => UsesToken(context.Request) ? Scheme : IdentityConstants.ApplicationScheme);
        return services;
    }
}

/// <summary>Authorization ヘッダーの Bearer トークンを確かめ、連携用アカウントとして認証する。</summary>
/// <param name="options">認証方式の設定。</param>
/// <param name="logger">ログの作成元。</param>
/// <param name="encoder">URL の符号化。</param>
public sealed partial class ApiTokenAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    /// <inheritdoc/>
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return AuthenticateResult.NoResult();
        }

        var token = header["Bearer ".Length..].Trim();
        var identity = await Context.RequestServices.GetRequiredService<ApiTokenValidator>().ValidateAsync(token, Context.RequestAborted);
        if (identity is null)
        {
            // どの理由（形が違う・不明・失効・期限切れ）で断ったかは、呼び出し側には教えない。
            LogFailed(Logger, Request.Path);
            return AuthenticateResult.Fail("トークンが正しくありません。");
        }

        var claims = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.Name, ApiTokenAuthentication.UserNamePrefix + identity.Name),
                new Claim(ApiTokenAuthentication.ApiClientIdClaim, identity.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            ],
            Scheme.Name);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(claims), Scheme.Name));
    }

    /// <inheritdoc/>
    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.Headers.WWWAuthenticate = "Bearer";
        // 理由によらず同じ本文にする（どの理由で断ったかは教えない）。
        return WriteProblemAsync(StatusCodes.Status401Unauthorized, "認証できません。", "API トークンがないか、正しくありません。");
    }

    /// <inheritdoc/>
    protected override Task HandleForbiddenAsync(AuthenticationProperties properties)
        => WriteProblemAsync(StatusCodes.Status403Forbidden, "権限がありません。", "この API トークンには、この操作の権限がありません。");

    /// <summary>エラーを ProblemDetails の JSON で返す。</summary>
    /// <param name="status">HTTP のステータス。</param>
    /// <param name="title">タイトル。</param>
    /// <param name="detail">詳細。</param>
    /// <returns>非同期の処理。</returns>
    private Task WriteProblemAsync(int status, string title, string detail)
    {
        Response.StatusCode = status;
        return Response.WriteAsJsonAsync(
            new Microsoft.AspNetCore.Mvc.ProblemDetails { Status = status, Title = title, Detail = detail }, (System.Text.Json.JsonSerializerOptions?)null, "application/problem+json");
    }

    /// <summary>認証に失敗したことをログに残す（トークンそのものは残さない）。</summary>
    /// <param name="logger">ログの出力先。</param>
    /// <param name="path">要求のパス。</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "API トークンの認証に失敗しました（{Path}）。")]
    private static partial void LogFailed(ILogger logger, PathString path);
}
