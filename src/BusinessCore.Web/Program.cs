using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using BusinessCore.Application;
using BusinessCore.Application.Abstractions;
using BusinessCore.Infrastructure;
using BusinessCore.Infrastructure.Persistence;
using BusinessCore.Web.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Authorization;
using Microsoft.Extensions.WebEncoders;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

// 日本語を数値文字参照（&#x5F97; など）にせず、そのまま HTML に出力する。
builder.Services.Configure<WebEncoderOptions>(options => options.TextEncoderSettings = new TextEncoderSettings(UnicodeRanges.All));

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();
builder.Services.Configure<DemoOptions>(builder.Configuration.GetSection(DemoOptions.SectionName));

builder.Services.AddApiTokenAuthentication();

builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Account/Login";
    options.LogoutPath = "/Account/Logout";
    options.AccessDeniedPath = "/Account/AccessDenied";
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.SlidingExpiration = true;

    // JSON API（/api）は、ログイン画面や権限エラーの画面へリダイレクトせず、401・403 を返す（fetch が HTML を受け取らないように）。
    // それ以外は、Cookie 認証の既定の動き（Ajax なら 401・403、画面ならリダイレクト）のままにする。
    var defaultRedirectToLogin = options.Events.OnRedirectToLogin;
    var defaultRedirectToAccessDenied = options.Events.OnRedirectToAccessDenied;
    options.Events.OnRedirectToLogin = context => RespondOrDefault(context, StatusCodes.Status401Unauthorized, defaultRedirectToLogin);
    options.Events.OnRedirectToAccessDenied = context => RespondOrDefault(context, StatusCodes.Status403Forbidden, defaultRedirectToAccessDenied);
});

builder.Services.AddControllersWithViews(options =>
{
    // 既定ですべての画面をログイン必須にし、ログイン画面だけ [AllowAnonymous] で開ける。
    options.Filters.Add(new AuthorizeFilter(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build()));
    options.Filters.Add<PermissionLoadFilter>();
    // 偽造防止トークンは、画面（Cookie）の要求で確認する。/api への Bearer 付きの要求は、Cookie に頼らないので省く。
    options.Filters.Add<BearerAwareAntiforgeryFilter>();
    options.Filters.Add<NotFoundExceptionFilter>();
    options.ModelBindingMessageProvider.UseJapanese();
});

if (builder.Environment.IsDevelopment())
{
    builder.Services.AddDatabaseDeveloperPageExceptionFilter();
}

var app = builder.Build();

await app.Services.InitializeDatabaseAsync(app.Configuration);

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

// JSON API（/api）の想定外の例外は、HTML のエラー画面ではなく、ProblemDetails の 500 で返す（呼び出し側が、再試行してよい障害だと分かるように）。
// 例外は、あとに登録したハンドラーが先に受けるので、画面用の /Home/Error より後に登録する。
app.UseWhen(
    context => context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase),
    api => api.UseExceptionHandler(handler => handler.Run(context =>
    {
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        return context.Response.WriteAsJsonAsync(
            new ProblemDetails { Status = StatusCodes.Status500InternalServerError, Title = "サーバーでエラーが発生しました。", Detail = "しばらくしてから、もう一度試してください。" },
            (System.Text.Json.JsonSerializerOptions?)null,
            "application/problem+json");
    })));

var japanese = new CultureInfo("ja-JP");
app.UseRequestLocalization(new RequestLocalizationOptions
{
    DefaultRequestCulture = new RequestCulture(japanese),
    SupportedCultures = [japanese],
    SupportedUICultures = [japanese],
});

app.UseHttpsRedirection();
app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

await app.RunAsync();

// JSON API（/api）への要求なら、引数の statusCode のステータスだけを返す（リダイレクトしない）。
// そのほかは、Cookie 認証の既定の処理（defaultHandler）に任せる。
static Task RespondOrDefault(RedirectContext<CookieAuthenticationOptions> context, int statusCode, Func<RedirectContext<CookieAuthenticationOptions>, Task> defaultHandler)
{
    if (context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
    {
        context.Response.StatusCode = statusCode;
        return Task.CompletedTask;
    }

    return defaultHandler(context);
}

/// <summary>結合テスト（WebApplicationFactory）から参照するための宣言。</summary>
public partial class Program;
