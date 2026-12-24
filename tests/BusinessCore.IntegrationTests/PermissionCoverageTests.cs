using System.Net;
using System.Reflection;
using BusinessCore.Application.Common;
using BusinessCore.Domain.Permissions;
using BusinessCore.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.IntegrationTests;

/// <summary>
/// 権限のない操作を、画面を経由せずに URL へ直接アクセスしても拒否できているかの確認。
/// 全コントローラーの全アクションをリフレクションで集め、機能ごとの権限（照会・登録・取消）を段階的に下げたユーザーで直接呼ぶ。
/// 新しい画面を足したときに権限の指定を忘れると、この確認で見つかる。
/// </summary>
public class PermissionCoverageTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    /// <summary>権限を確かめるデモユーザー。</summary>
    private const string UserName = "sales@demo.local";

    /// <summary>権限の指定がなくてよいコントローラー（ログイン前後の共通の画面、検索 API、自分の担当者印）。管理者だけのアクション（<c>[Authorize(Roles = Roles.Admin)]</c>）は機能ごとの権限を持たないので別に確かめる。</summary>
    private static readonly HashSet<string> ExemptControllers = ["Account", "Home", "Lookup", "MySeal"];

    /// <summary>権限の指定がなくてよいアクション（印の画像の表示と、自分の担当者印の登録・削除、API トークンの疎通確認 <c>ApiMe.Get</c>）。</summary>
    private static readonly HashSet<string> ExemptActions = ["Seals.Image", "Seals.UploadMine", "Seals.DeleteMine", "ApiMe.Get"];

    /// <summary>画面を介さず呼べる1つの入口（コントローラーのアクション）。</summary>
    /// <param name="Name">「コントローラー.アクション」の名前。</param>
    /// <param name="Url">呼び出す URL。</param>
    /// <param name="IsPost">POST か（false なら GET）。</param>
    /// <param name="Required">必要な操作。指定がなければ null。</param>
    /// <param name="IsApi">JSON API か（API は、拒否をリダイレクトでなく 403 で返す）。</param>
    /// <param name="AdminOnly">管理者だけが使える入口か（<c>[Authorize(Roles = Roles.Admin)]</c>。機能ごとの権限は持たない）。</param>
    private sealed record Endpoint(string Name, string Url, bool IsPost, PermissionLevel? Required, bool IsApi = false, bool AdminOnly = false);

    /// <summary>アクション（またはコントローラー）が、管理者のロールだけに限られているか（匿名の許可がないこと）。</summary>
    /// <param name="method">アクション。</param>
    /// <returns>管理者だけなら true。</returns>
    private static bool IsAdminOnly(MethodInfo method)
    {
        var attributes = method.GetCustomAttributes(true).Concat(method.DeclaringType!.GetCustomAttributes(true)).ToList();
        return attributes.OfType<AuthorizeAttribute>().Any(a => a.Roles is not null && a.Roles.Split(',').Contains(Roles.Admin))
            && !attributes.OfType<AllowAnonymousAttribute>().Any();
    }

    /// <summary>コードマスタ（部署・単位）は、アクション内で権限を判定している。アクション名から必要な操作を決める。</summary>
    private static PermissionLevel? InlineLevel(string action) => action switch
    {
        "Index" => PermissionLevel.View,
        "Create" or "Edit" => PermissionLevel.Edit,
        "SetActive" => PermissionLevel.Cancel,
        _ => null,
    };

    /// <summary>属性（クラスとメソッド）に付いた権限の指定のうち、いちばん強い操作を返す。</summary>
    private static PermissionLevel? RequiredByAttribute(MethodInfo method)
    {
        var levels = method.GetCustomAttributesData().Concat(method.DeclaringType!.GetCustomAttributesData())
            .Concat(method.ReflectedType!.GetCustomAttributesData())
            .Where(a => a.AttributeType == typeof(RequirePermissionAttribute))
            .Select(a => (PermissionLevel)Convert.ToInt32(a.ConstructorArguments[1].Value, System.Globalization.CultureInfo.InvariantCulture))
            .ToList();
        return levels.Count == 0 ? null : levels.Max();
    }

    /// <summary>アクションの戻り値か（<c>IActionResult</c>、<c>ActionResult&lt;T&gt;</c>、それらを <c>Task</c> で包んだもの）。</summary>
    /// <param name="type">メソッドの戻り値の型。</param>
    /// <returns>アクションの戻り値なら true。</returns>
    private static bool ReturnsActionResult(Type type)
    {
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Task<>))
        {
            type = type.GetGenericArguments()[0];
        }

        return typeof(IActionResult).IsAssignableFrom(type) || typeof(IConvertToActionResult).IsAssignableFrom(type);
    }

    /// <summary>Web アプリのすべてのアクションを集める。</summary>
    private static List<Endpoint> Endpoints()
    {
        var result = new List<Endpoint>();
        var controllers = typeof(RequirePermissionAttribute).Assembly.GetTypes()
            .Where(t => t is { IsAbstract: false, IsPublic: true } && typeof(ControllerBase).IsAssignableFrom(t));
        foreach (var controller in controllers)
        {
            var name = controller.Name[..^"Controller".Length];
            var inline = controller.BaseType is { IsGenericType: true } b && b.GetGenericTypeDefinition().Name.StartsWith("CodeMasterController", StringComparison.Ordinal);
            foreach (var method in controller.GetMethods(BindingFlags.Public | BindingFlags.Instance))
            {
                var isAction = method.DeclaringType!.Assembly == controller.Assembly
                    && method.GetCustomAttribute<NonActionAttribute>() is null
                    && (ReturnsActionResult(method.ReturnType) || method.GetCustomAttributes().OfType<HttpMethodAttribute>().Any());
                if (!isAction)
                {
                    continue;
                }

                var action = method.GetCustomAttribute<ActionNameAttribute>()?.Name ?? method.Name;
                var required = RequiredByAttribute(method);
                if (inline && required is PermissionLevel.View or null)
                {
                    required = InlineLevel(action) ?? required;
                }

                var isApi = controller.GetCustomAttribute<ApiControllerAttribute>() is not null;
                var url = isApi
                    ? "/" + (controller.GetCustomAttribute<RouteAttribute>()?.Template ?? throw new InvalidOperationException($"{name} に [Route] がありません。"))
                    : $"/{name}/{action}/1";
                result.Add(new Endpoint($"{name}.{action}", url, method.GetCustomAttribute<HttpPostAttribute>() is not null, required, isApi, IsAdminOnly(method)));
            }
        }

        return result;
    }

    /// <summary>すべての機能の権限を、指定した段階にそろえる（0=権限なし、1=照会のみ、2=登録・変更まで、3=取消まで）。</summary>
    private async Task SetLevelAsync(int level)
    {
        var admin = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await admin.DemoLoginAsync("admin@demo.local");
        var id = await DbAsync(db => db.Employees.Where(e => e.UserName == UserName).Select(e => e.Id).SingleAsync());
        var (_, token) = await admin.GetFormAsync($"/Permissions/Employee/{id}");
        var fields = new Dictionary<string, string>();
        for (var i = 0; i < PermissionFeatures.All.Count; i++)
        {
            fields[$"Rows[{i}].Feature"] = $"{(int)PermissionFeatures.All[i]}";
            fields[$"Rows[{i}].View"] = level >= 1 ? "true" : "false";
            // 仕訳・勘定科目など、登録や取消のない機能には、その操作を設定できない。
            var feature = PermissionFeatures.All[i];
            fields[$"Rows[{i}].Edit"] = level >= 2 && PermissionFeatures.Supports(feature, PermissionLevel.Edit) ? "true" : "false";
            fields[$"Rows[{i}].Cancel"] = level >= 3 && PermissionFeatures.Supports(feature, PermissionLevel.Cancel) ? "true" : "false";
        }

        Assert.Equal(HttpStatusCode.Redirect, (await admin.PostFormAsync($"/Permissions/Employee/{id}", token, fields)).StatusCode);
    }

    /// <summary>拒否されたか（画面はアクセス拒否の画面へのリダイレクト、JSON API は 403）。</summary>
    private static bool IsDenied(HttpResponseMessage response, bool isApi)
        => isApi
            ? response.StatusCode == HttpStatusCode.Forbidden
            : response.StatusCode == HttpStatusCode.Redirect && response.Headers.Location!.ToString().Contains("AccessDenied", StringComparison.Ordinal);

    [Fact]
    public void すべてのアクションに権限の指定があり例外は決めたものだけ()
    {
        var endpoints = Endpoints();

        Assert.True(endpoints.Count > 150, $"アクションの収集に失敗しています（{endpoints.Count}件）。");
        // JSON API（ActionResult<T> を返す）も集められていること。拾えていないと、API の権限の付け忘れに気づけない。
        Assert.Contains(endpoints, e => e.IsApi && e.Name == "SalesDashboardApi.Get" && e.Required == PermissionLevel.View);
        // 管理者だけの入口が拾えていること（拾えないと、次の確認が空振りする）。
        Assert.Contains(endpoints, e => e is { AdminOnly: true, Name: "MonthlyBalanceRebuild.Rebuild", IsPost: true });
        var missing = endpoints
            .Where(e => e.Required is null && !e.AdminOnly && !ExemptControllers.Contains(e.Name.Split('.')[0]) && !ExemptActions.Contains(e.Name))
            .Select(e => e.Name).Distinct().ToList();
        Assert.True(missing.Count == 0, $"権限の指定がないアクション: {string.Join(", ", missing)}");

        // 登録・変更・取消をする POST は、照会だけの権限で通ってはいけない。
        var weakPosts = endpoints.Where(e => e.IsPost && e.Required == PermissionLevel.View).Select(e => e.Name).ToList();
        Assert.True(weakPosts.Count == 0, $"照会の権限だけで呼べる POST: {string.Join(", ", weakPosts)}");

        // 登録・変更の入力画面（GET）も、照会の権限だけで開けてはいけない（属性の書き換えに気づけるよう、名前で決めている）。会社の画面は、照会のユーザーには入力欄を無効にして同じ URL で見せるので除く。
        string[] inputScreens = ["Create", "Edit", "Import", "Direct", "Correct"];
        var weakScreens = endpoints.Where(e => !e.IsPost && e.Required == PermissionLevel.View && inputScreens.Contains(e.Name.Split('.')[1]) && e.Name != "Company.Edit").Select(e => e.Name).ToList();
        Assert.True(weakScreens.Count == 0, $"照会の権限だけで開ける入力画面: {string.Join(", ", weakScreens)}");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task 権限を超える操作は画面を通さずに直接呼んでも拒否される(int level)
    {
        await SetLevelAsync(level);
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync(UserName);
        var (_, token) = await client.GetFormAsync("/");
        var endpoints = Endpoints().Where(e => e.Required is not null).ToList();
        var notDenied = new List<string>();
        var wronglyDenied = new List<string>();

        foreach (var endpoint in endpoints)
        {
            var allowed = (int)endpoint.Required!.Value <= level;
            if (allowed && endpoint.IsPost)
            {
                continue; // 通る POST は、実際に登録・取消をしてしまうので呼ばない。
            }

            var response = endpoint.IsPost
                ? await client.PostFormAsync(endpoint.Url, token, new Dictionary<string, string>())
                : await client.GetAsync(new Uri(endpoint.Url, UriKind.Relative));
            if (!allowed && !IsDenied(response, endpoint.IsApi))
            {
                notDenied.Add($"{(endpoint.IsPost ? "POST" : "GET")} {endpoint.Url}（{response.StatusCode}）");
            }
            else if (allowed && IsDenied(response, endpoint.IsApi))
            {
                wronglyDenied.Add($"GET {endpoint.Url}");
            }
        }

        Assert.True(notDenied.Count == 0, $"権限がないのに拒否されなかった入口: {string.Join(", ", notDenied)}");
        Assert.True(wronglyDenied.Count == 0, $"権限があるのに拒否された入口: {string.Join(", ", wronglyDenied)}");
    }

    [Fact]
    public async Task 管理者だけの入口は機能の権限をすべて持つ営業ユーザーでも拒否される()
    {
        await SetLevelAsync(3);
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync(UserName);
        var (_, token) = await client.GetFormAsync("/");
        var notDenied = new List<string>();

        foreach (var endpoint in Endpoints().Where(e => e.AdminOnly))
        {
            var response = endpoint.IsPost
                ? await client.PostFormAsync(endpoint.Url, token, new Dictionary<string, string>())
                : await client.GetAsync(new Uri(endpoint.Url, UriKind.Relative));
            if (!IsDenied(response, endpoint.IsApi))
            {
                notDenied.Add($"{(endpoint.IsPost ? "POST" : "GET")} {endpoint.Url}（{response.StatusCode}）");
            }
        }

        Assert.True(notDenied.Count == 0, $"管理者でないのに拒否されなかった入口: {string.Join(", ", notDenied)}");
    }
}
