using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Integration;
using BusinessCore.Application.Permissions;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Integration;
using BusinessCore.Domain.Permissions;
using BusinessCore.Web.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>
/// API トークン認証（連携用アカウント）の確認。トークンの発行・失効・再発行、Bearer での認証、権限、画面に入れないこと、管理画面の流れ。
/// 同じ DB を共有するので、連携名はテストごとに一意にする。
/// </summary>
public partial class ApiTokenTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    [GeneratedRegex("value=\"(bcs_[A-Za-z0-9_-]+)\"")]
    private static partial Regex TokenInHtml();

    private HttpClient NewClient() => Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static string UniqueName() => $"テスト連携-{Guid.NewGuid():N}"[..30];

    /// <summary>指定した機能の権限（照会・登録）を持つ連携用アカウントを作り、発行されたトークンを返す。</summary>
    private Task<IssuedApiToken> IssueAsync(string? name = null, DateOnly? expiresOn = null, params (PermissionFeature Feature, bool View, bool Edit)[] grants)
        => WithAsync(sp =>
        {
            var input = ApiClientInput.Blank();
            input.Name = name ?? UniqueName();
            input.ExpiresOn = expiresOn;
            foreach (var (feature, view, edit) in grants)
            {
                var row = input.Rows.Single(r => r.Feature == feature);
                (row.View, row.Edit) = (view, edit);
            }

            return sp.GetRequiredService<ApiClientService>().CreateAsync(input);
        });

    private static async Task<HttpResponseMessage> GetAsync(HttpClient client, string url, string? token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await client.SendAsync(request);
    }

    private Task<ApiClient> ClientRowAsync(int id) => DbAsync(db => db.ApiClients.AsNoTracking().SingleAsync(c => c.Id == id));

    private async Task<HttpClient> AdminAsync()
    {
        var client = NewClient();
        await client.DemoLoginAsync("admin@demo.local");
        return client;
    }

    [Fact]
    public async Task 有効なトークンで連携名と権限を取得できる()
    {
        var issued = await IssueAsync(null, null, (PermissionFeature.Receipts, true, true));

        var response = await GetAsync(NewClient(), "/api/me", issued.Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(issued.Name, json.RootElement.GetProperty("name").GetString());
        var permissions = json.RootElement.GetProperty("permissions");
        var grant = Assert.Single(permissions.EnumerateArray());
        Assert.Equal((int)PermissionFeature.Receipts, grant.GetProperty("feature").GetInt32());
        Assert.True(grant.GetProperty("view").GetBoolean());
        Assert.True(grant.GetProperty("edit").GetBoolean());
        Assert.False(grant.GetProperty("cancel").GetBoolean());
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString() ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public async Task トークンがないか正しくなければ401で原因は教えない()
    {
        var issued = await IssueAsync();
        var client = NewClient();

        var none = await GetAsync(client, "/api/me", null);
        var unknown = await GetAsync(client, "/api/me", ApiToken.Generate());
        var broken = await GetAsync(client, "/api/me", "bcs_短い");
        var otherKind = await GetAsync(client, "/api/me", "eyJhbGciOiJIUzI1NiJ9.e30.x");
        var tampered = await GetAsync(client, "/api/me", issued.Token[..^1] + (issued.Token[^1] == 'A' ? 'B' : 'A'));

        foreach (var response in new[] { none, unknown, broken, otherKind, tampered })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Contains("Bearer", response.Headers.WwwAuthenticate.ToString(), StringComparison.Ordinal);
            Assert.DoesNotContain(issued.Name, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Cookieでログインした人は疎通確認のAPIを呼べない()
    {
        var client = await AdminAsync();

        var response = await client.GetAsync(new Uri("/api/me", UriKind.Relative));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task 失効するとその場でトークンが使えなくなる()
    {
        var issued = await IssueAsync();
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(NewClient(), "/api/me", issued.Token)).StatusCode);

        await WithAsync(async sp =>
        {
            await sp.GetRequiredService<ApiClientService>().RevokeAsync(issued.ApiClientId);
            return 0;
        });

        Assert.Equal(HttpStatusCode.Unauthorized, (await GetAsync(NewClient(), "/api/me", issued.Token)).StatusCode);
        Assert.NotNull((await ClientRowAsync(issued.ApiClientId)).RevokedAt);
    }

    [Fact]
    public async Task 有効期限の当日までは使え翌日からは使えない()
    {
        var today = Factory.Services.GetRequiredService<TimeProvider>().Today();
        var lastDay = await IssueAsync(null, today);
        var expired = await IssueAsync(null, today);
        await DbAsync(db => db.ApiClients.Where(c => c.Id == expired.ApiClientId).ExecuteUpdateAsync(s => s.SetProperty(c => c.ExpiresOn, today.AddDays(-1))));

        Assert.Equal(HttpStatusCode.OK, (await GetAsync(NewClient(), "/api/me", lastDay.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await GetAsync(NewClient(), "/api/me", expired.Token)).StatusCode);
    }

    [Fact]
    public async Task 再発行すると以前のトークンは使えず新しいトークンが使える()
    {
        var first = await IssueAsync();

        var second = await WithAsync(sp => sp.GetRequiredService<ApiClientService>().ReissueAsync(first.ApiClientId));

        Assert.NotEqual(first.Token, second.Token);
        Assert.Equal(first.ApiClientId, second.ApiClientId);
        Assert.Equal(HttpStatusCode.Unauthorized, (await GetAsync(NewClient(), "/api/me", first.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(NewClient(), "/api/me", second.Token)).StatusCode);
    }

    [Fact]
    public async Task データベースにはハッシュだけを保存しトークンそのものは残さない()
    {
        var issued = await IssueAsync();

        var row = await ClientRowAsync(issued.ApiClientId);

        Assert.Equal(ApiToken.Hash(issued.Token), row.TokenHash);
        Assert.NotEqual(issued.Token, row.TokenHash);
        Assert.StartsWith(row.TokenPrefix, issued.Token, StringComparison.Ordinal);
        Assert.True(row.TokenPrefix.Length < issued.Token.Length);
        var anywhere = await DbAsync(db => db.ApiClients.AsNoTracking()
            .AnyAsync(c => c.Name == issued.Token || c.TokenHash == issued.Token || c.TokenPrefix == issued.Token || c.CreatedBy == issued.Token));
        Assert.False(anywhere);
    }

    [Fact]
    public async Task トークンでは画面に入れずCookieのログインを求められる()
    {
        var issued = await IssueAsync(null, null, (PermissionFeature.Customers, true, true), (PermissionFeature.Ledgers, true, false));

        var screen = await GetAsync(NewClient(), "/Customers", issued.Token);
        var home = await GetAsync(NewClient(), "/", issued.Token);

        Assert.Equal(HttpStatusCode.Redirect, screen.StatusCode);
        Assert.Contains("/Account/Login", screen.Headers.Location!.ToString(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Redirect, home.StatusCode);
        Assert.Contains("/Account/Login", home.Headers.Location!.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 権限はトークン自身のもので社員や管理者の権限は使わない()
    {
        var withSales = await IssueAsync(null, null, (PermissionFeature.SalesSlips, true, false));
        var withoutSales = await IssueAsync(null, null, (PermissionFeature.Receipts, true, true));
        var client = NewClient();

        var allowed = await GetAsync(client, "/api/sales-dashboard?from=2031-01-01&to=2031-01-31", withSales.Token);
        var denied = await GetAsync(client, "/api/sales-dashboard?from=2031-01-01&to=2031-01-31", withoutSales.Token);

        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }

    [Fact]
    public async Task 最後に使った日時は1分に1回だけ更新する()
    {
        var issued = await IssueAsync();
        Assert.Null((await ClientRowAsync(issued.ApiClientId)).LastUsedAt);

        await GetAsync(NewClient(), "/api/me", issued.Token);
        var first = (await ClientRowAsync(issued.ApiClientId)).LastUsedAt;
        await GetAsync(NewClient(), "/api/me", issued.Token);
        var second = (await ClientRowAsync(issued.ApiClientId)).LastUsedAt;

        Assert.NotNull(first);
        Assert.Equal(first, second);

        var old = first.Value.AddMinutes(-5);
        await DbAsync(db => db.ApiClients.Where(c => c.Id == issued.ApiClientId).ExecuteUpdateAsync(s => s.SetProperty(c => c.LastUsedAt, old)));
        await GetAsync(NewClient(), "/api/me", issued.Token);

        Assert.True((await ClientRowAsync(issued.ApiClientId)).LastUsedAt > old.AddMinutes(1));
    }

    [Fact]
    public async Task 最後に使った日時を書いても更新者と更新日時は動かない()
    {
        var issued = await IssueAsync();
        var before = await ClientRowAsync(issued.ApiClientId);

        await GetAsync(NewClient(), "/api/me", issued.Token);
        var after = await ClientRowAsync(issued.ApiClientId);

        Assert.NotNull(after.LastUsedAt);
        Assert.Equal(before.UpdatedBy, after.UpdatedBy);
        Assert.Equal(before.UpdatedAt, after.UpdatedAt);
    }

    [Fact]
    public async Task 作成の入力の誤りは受け付けない()
    {
        var existing = await IssueAsync();
        var today = Factory.Services.GetRequiredService<TimeProvider>().Today();

        await Assert.ThrowsAsync<DomainException>(() => IssueAsync(existing.Name));
        await Assert.ThrowsAsync<DomainException>(() => IssueAsync("   "));
        await Assert.ThrowsAsync<DomainException>(() => IssueAsync(new string('あ', ApiClient.NameMaxLength + 1)));
        await Assert.ThrowsAsync<DomainException>(() => IssueAsync(null, today.AddDays(-1)));
    }

    [Fact]
    public async Task 登録だけを許可すると照会も許可になる()
    {
        var issued = await IssueAsync(null, null, (PermissionFeature.Receipts, false, true));

        var input = await WithAsync(sp => sp.GetRequiredService<ApiClientService>().GetAsync(issued.ApiClientId));

        var receipts = input.Rows.Single(r => r.Feature == PermissionFeature.Receipts);
        Assert.True(receipts.View);
        Assert.True(receipts.Edit);
        Assert.DoesNotContain(input.Rows, r => r.Feature == PermissionFeature.Permissions);
    }

    [Fact]
    public async Task その機能にない操作は許可できない()
    {
        // 仕訳・元帳には、登録・変更がない。
        await Assert.ThrowsAsync<DomainException>(() => IssueAsync(null, null, (PermissionFeature.Ledgers, true, true)));
    }

    [Fact]
    public async Task 失効したアカウントは変更も再発行もできない()
    {
        var issued = await IssueAsync();
        await WithAsync(async sp =>
        {
            await sp.GetRequiredService<ApiClientService>().RevokeAsync(issued.ApiClientId);
            return 0;
        });

        var input = await WithAsync(sp => sp.GetRequiredService<ApiClientService>().GetAsync(issued.ApiClientId));

        await Assert.ThrowsAsync<DomainException>(() => WithAsync(async sp =>
        {
            await sp.GetRequiredService<ApiClientService>().UpdateAsync(issued.ApiClientId, input);
            return 0;
        }));
        await Assert.ThrowsAsync<DomainException>(() => WithAsync(sp => sp.GetRequiredService<ApiClientService>().ReissueAsync(issued.ApiClientId)));
    }

    [Fact]
    public async Task 権限を変更すると次の要求から反映される()
    {
        var issued = await IssueAsync(null, null, (PermissionFeature.SalesSlips, true, false));
        var client = NewClient();
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(client, "/api/sales-dashboard?from=2031-01-01&to=2031-01-31", issued.Token)).StatusCode);

        await WithAsync(async sp =>
        {
            var service = sp.GetRequiredService<ApiClientService>();
            var input = await service.GetAsync(issued.ApiClientId);
            input.Rows.Single(r => r.Feature == PermissionFeature.SalesSlips).View = false;
            await service.UpdateAsync(issued.ApiClientId, input);
            return 0;
        });

        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync(client, "/api/sales-dashboard?from=2031-01-01&to=2031-01-31", issued.Token)).StatusCode);
    }

    [Fact]
    public async Task 管理画面で作成して発行されたトークンが使え一覧にはトークンが出ない()
    {
        var admin = await AdminAsync();
        var name = UniqueName();
        var (_, token) = await admin.GetFormAsync("/ApiClients/Create");
        var fields = new Dictionary<string, string> { ["Name"] = name };
        for (var i = 0; i < ApiClientService.Features.Count; i++)
        {
            var feature = ApiClientService.Features[i];
            fields[$"Rows[{i}].Feature"] = $"{(int)feature}";
            fields[$"Rows[{i}].View"] = feature == PermissionFeature.Receipts ? "true" : "false";
            fields[$"Rows[{i}].Edit"] = feature == PermissionFeature.Receipts ? "true" : "false";
            fields[$"Rows[{i}].Cancel"] = "false";
        }

        var created = await admin.PostFormAsync("/ApiClients/Create", token, fields);

        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        Assert.Contains("no-store", created.Headers.CacheControl?.ToString() ?? string.Empty, StringComparison.Ordinal);
        var html = await created.Content.ReadAsStringAsync();
        var issued = TokenInHtml().Match(html).Groups[1].Value;
        Assert.NotEmpty(issued);
        var me = await GetAsync(NewClient(), "/api/me", issued);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        Assert.Contains("入金・銀行・口座", await me.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        var index = await admin.GetStringAsync(new Uri("/ApiClients", UriKind.Relative));
        Assert.Contains(name, index, StringComparison.Ordinal);
        Assert.DoesNotContain(issued, index, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 管理画面で再発行と失効ができる()
    {
        var issued = await IssueAsync();
        var admin = await AdminAsync();
        var (_, token) = await admin.GetFormAsync("/ApiClients");

        var reissued = await admin.PostFormAsync($"/ApiClients/Reissue/{issued.ApiClientId}", token, new Dictionary<string, string>());
        var newToken = TokenInHtml().Match(await reissued.Content.ReadAsStringAsync()).Groups[1].Value;

        Assert.NotEmpty(newToken);
        Assert.NotEqual(issued.Token, newToken);
        Assert.Equal(HttpStatusCode.Unauthorized, (await GetAsync(NewClient(), "/api/me", issued.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(NewClient(), "/api/me", newToken)).StatusCode);

        var revoked = await admin.PostFormAsync($"/ApiClients/Revoke/{issued.ApiClientId}", token, new Dictionary<string, string>());

        Assert.Equal(HttpStatusCode.Redirect, revoked.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await GetAsync(NewClient(), "/api/me", newToken)).StatusCode);
    }

    [Fact]
    public async Task 管理者でない人は管理画面に入れない()
    {
        var client = NewClient();
        await client.DemoLoginAsync("sales@demo.local");
        var (_, token) = await client.GetFormAsync("/");

        var index = await client.GetAsync(new Uri("/ApiClients", UriKind.Relative));
        var create = await client.PostFormAsync("/ApiClients/Create", token, new Dictionary<string, string> { ["Name"] = UniqueName() });

        Assert.Equal(HttpStatusCode.Redirect, index.StatusCode);
        Assert.Contains("AccessDenied", index.Headers.Location!.ToString(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Redirect, create.StatusCode);
        Assert.Contains("AccessDenied", create.Headers.Location!.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void トークンで認証された要求だけが連携用アカウントのIdを持つ()
    {
        static HttpCurrentUser UserOf(string authenticationType)
        {
            var identity = new ClaimsIdentity([new Claim(ApiTokenAuthentication.ApiClientIdClaim, "5")], authenticationType);
            return new HttpCurrentUser(new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) } });
        }

        Assert.Equal(5, UserOf(ApiTokenAuthentication.Scheme).ApiClientId);
        // Cookie のログインに同じ名前のクレームが紛れても、連携用アカウントとしては扱わない。
        Assert.Null(UserOf(IdentityConstants.ApplicationScheme).ApiClientId);
        Assert.Null(new HttpCurrentUser(new HttpContextAccessor()).ApiClientId);
    }

    [Fact]
    public async Task Cookieでログイン済みでも不正なBearerを付けると401になる()
    {
        var client = await AdminAsync();

        var response = await GetAsync(client, "/api/sales-dashboard?from=2031-01-01&to=2031-01-31", ApiToken.Generate());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task 管理者のCookieに権限のないトークンを付けるとトークンの権限で403になる()
    {
        var withoutSales = await IssueAsync(null, null, (PermissionFeature.Receipts, true, true));
        var admin = await AdminAsync();
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(new Uri("/api/sales-dashboard?from=2031-01-01&to=2031-01-31", UriKind.Relative))).StatusCode);

        var response = await GetAsync(admin, "/api/sales-dashboard?from=2031-01-01&to=2031-01-31", withoutSales.Token);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task トークンでは管理者だけの画面にも入れない()
    {
        var issued = await IssueAsync(null, null, (PermissionFeature.Customers, true, true));

        foreach (var url in new[] { "/ApiClients", "/ApiClients/Create" })
        {
            var response = await GetAsync(NewClient(), url, issued.Token);

            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Contains("/Account/Login", response.Headers.Location!.ToString(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Bearerの書き方が揺れても正しいトークンは通り空のトークンは通らない()
    {
        var issued = await IssueAsync();
        var client = NewClient();

        using var lower = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        lower.Headers.TryAddWithoutValidation("Authorization", "bearer " + issued.Token);
        using var upperPath = new HttpRequestMessage(HttpMethod.Get, "/API/me");
        upperPath.Headers.Authorization = new AuthenticationHeaderValue("Bearer", issued.Token);

        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(lower)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(upperPath)).StatusCode);

        foreach (var value in new[] { "Bearer ", "Bearer", "Bearer    ", "Basic " + issued.Token })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/me");
            request.Headers.TryAddWithoutValidation("Authorization", value);

            Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(request)).StatusCode);
        }
    }

    [Fact]
    public async Task 断る理由が違っても401の応答は同じ()
    {
        var revoked = await IssueAsync();
        await WithAsync(async sp =>
        {
            await sp.GetRequiredService<ApiClientService>().RevokeAsync(revoked.ApiClientId);
            return 0;
        });
        var today = Factory.Services.GetRequiredService<TimeProvider>().Today();
        var expired = await IssueAsync(null, today);
        await DbAsync(db => db.ApiClients.Where(c => c.Id == expired.ApiClientId).ExecuteUpdateAsync(s => s.SetProperty(c => c.ExpiresOn, today.AddDays(-1))));
        var client = NewClient();

        var responses = new List<HttpResponseMessage>
        {
            await GetAsync(client, "/api/me", revoked.Token),
            await GetAsync(client, "/api/me", expired.Token),
            await GetAsync(client, "/api/me", ApiToken.Generate()),
            await GetAsync(client, "/api/me", "bcs_短い"),
        };

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode));
        Assert.Single(responses.Select(r => r.Headers.WwwAuthenticate.ToString()).Distinct());
        Assert.Single(responses.Select(r => r.Content.ReadAsStringAsync().GetAwaiter().GetResult()).Distinct());
    }

    [Fact]
    public async Task 作成で権限の検査に落ちたら連携用アカウントは残らず同じ名前でやり直せる()
    {
        var name = UniqueName();

        await Assert.ThrowsAsync<DomainException>(() => IssueAsync(name, null, (PermissionFeature.Ledgers, true, true)));

        Assert.False(await DbAsync(db => db.ApiClients.AnyAsync(c => c.Name == name)));
        var issued = await IssueAsync(name, null, (PermissionFeature.Receipts, true, false));
        Assert.Equal(name, issued.Name);
    }

    [Fact]
    public async Task 更新で過去の有効期限は受け付けない()
    {
        var issued = await IssueAsync(null, null, (PermissionFeature.Receipts, true, false));
        var today = Factory.Services.GetRequiredService<TimeProvider>().Today();

        await Assert.ThrowsAsync<DomainException>(() => WithAsync(async sp =>
        {
            var service = sp.GetRequiredService<ApiClientService>();
            var input = await service.GetAsync(issued.ApiClientId);
            input.ExpiresOn = today.AddDays(-1);
            await service.UpdateAsync(issued.ApiClientId, input);
            return 0;
        }));
        Assert.Null((await ClientRowAsync(issued.ApiClientId)).ExpiresOn);
    }

    [Fact]
    public async Task 期限が過ぎたアカウントは期限を延ばさないと再発行できない()
    {
        var today = Factory.Services.GetRequiredService<TimeProvider>().Today();
        var expired = await IssueAsync(null, today);
        await DbAsync(db => db.ApiClients.Where(c => c.Id == expired.ApiClientId).ExecuteUpdateAsync(s => s.SetProperty(c => c.ExpiresOn, today.AddDays(-1))));

        await Assert.ThrowsAsync<DomainException>(() => WithAsync(sp => sp.GetRequiredService<ApiClientService>().ReissueAsync(expired.ApiClientId)));

        await WithAsync(async sp =>
        {
            var service = sp.GetRequiredService<ApiClientService>();
            var input = await service.GetAsync(expired.ApiClientId);
            input.ExpiresOn = today.AddDays(30);
            await service.UpdateAsync(expired.ApiClientId, input);
            return 0;
        });
        var reissued = await WithAsync(sp => sp.GetRequiredService<ApiClientService>().ReissueAsync(expired.ApiClientId));
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(NewClient(), "/api/me", reissued.Token)).StatusCode);
    }

    [Fact]
    public async Task 失効は最後の使用の書き込みと重なっても必ず通り更新者が残る()
    {
        var clients = new List<IssuedApiToken>();
        for (var i = 0; i < 6; i++)
        {
            clients.Add(await IssueAsync());
        }

        // 失効の読み書きの間に、トークンの使用（最後の使用の書き込みで行バージョンが進む）が割り込んでも、失効は失敗しない。
        var tasks = clients.SelectMany(c => new[]
        {
            Task.Run(async () =>
            {
                await DbAsync(db => db.ApiClients.Where(x => x.Id == c.ApiClientId).ExecuteUpdateAsync(s => s.SetProperty(x => x.LastUsedAt, (DateTime?)null)));
                await GetAsync(NewClient(), "/api/me", c.Token);
            }),
            Task.Run(() => WithAsync(async sp =>
            {
                await sp.GetRequiredService<ApiClientService>().RevokeAsync(c.ApiClientId);
                return 0;
            })),
        }).ToList();
        await Task.WhenAll(tasks);

        foreach (var c in clients)
        {
            var row = await ClientRowAsync(c.ApiClientId);
            Assert.NotNull(row.RevokedAt);
            Assert.NotNull(row.UpdatedAt);
            Assert.NotNull(row.UpdatedBy);
            Assert.Equal(HttpStatusCode.Unauthorized, (await GetAsync(NewClient(), "/api/me", c.Token)).StatusCode);
        }
    }

    [Fact]
    public async Task 存在しない連携用アカウントの失効は見つからないエラーになる()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => WithAsync(async sp =>
        {
            await sp.GetRequiredService<ApiClientService>().RevokeAsync(int.MaxValue);
            return 0;
        }));
    }

    [Fact]
    public async Task 権限設定の機能はトークンに行があっても効かない()
    {
        var issued = await IssueAsync(null, null, (PermissionFeature.Receipts, true, false));
        await DbAsync(async db =>
        {
            db.ApiClientAccessRules.Add(new ApiClientAccessRule { ApiClientId = issued.ApiClientId, Feature = PermissionFeature.Permissions, CanView = true, CanEdit = true });
            return await db.SaveChangesAsync();
        });

        var permissions = await WithAsync(sp => new PermissionService(
            sp.GetRequiredService<IAppDbContext>(), new FixedApiClientUser(issued.ApiClientId)).GetAsync());

        Assert.True(permissions.Can(PermissionFeature.Receipts, PermissionLevel.View));
        Assert.False(permissions.Can(PermissionFeature.Permissions, PermissionLevel.View));
        Assert.False(permissions.Can(PermissionFeature.Permissions, PermissionLevel.Edit));
    }

    [Fact]
    public async Task 管理画面の変更で権限と期限を保存でき検査に落ちると保存されない()
    {
        var issued = await IssueAsync(null, null, (PermissionFeature.Receipts, true, false));
        var admin = await AdminAsync();
        var (_, token) = await admin.GetFormAsync($"/ApiClients/Edit/{issued.ApiClientId}");
        var expires = Factory.Services.GetRequiredService<TimeProvider>().Today().AddDays(10);

        var saved = await admin.PostFormAsync($"/ApiClients/Edit/{issued.ApiClientId}", token, RowFields(
            f => f == PermissionFeature.SalesSlips ? (true, false) : (false, false), expires));

        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        Assert.Equal(expires, (await ClientRowAsync(issued.ApiClientId)).ExpiresOn);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(NewClient(), "/api/sales-dashboard?from=2031-01-01&to=2031-01-31", issued.Token)).StatusCode);

        // 仕訳・元帳には登録がないので、その機能に登録を付けると断られ、保存されない（画面は入力画面のまま）。
        var failed = await admin.PostFormAsync($"/ApiClients/Edit/{issued.ApiClientId}", token, RowFields(
            f => f == PermissionFeature.Ledgers ? (true, true) : (true, false), null));

        Assert.Equal(HttpStatusCode.OK, failed.StatusCode);
        Assert.Equal(expires, (await ClientRowAsync(issued.ApiClientId)).ExpiresOn);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(NewClient(), "/api/sales-dashboard?from=2031-01-01&to=2031-01-31", issued.Token)).StatusCode);
    }

    [Fact]
    public async Task 再発行の応答もキャッシュさせない()
    {
        var issued = await IssueAsync();
        var admin = await AdminAsync();
        var (_, token) = await admin.GetFormAsync("/ApiClients");

        var reissued = await admin.PostFormAsync($"/ApiClients/Reissue/{issued.ApiClientId}", token, new Dictionary<string, string>());

        Assert.Equal(HttpStatusCode.OK, reissued.StatusCode);
        Assert.Contains("no-store", reissued.Headers.CacheControl?.ToString() ?? string.Empty, StringComparison.Ordinal);
    }

    /// <summary>管理画面の入力（権限の行と期限）を、フォームの項目にする。</summary>
    private static Dictionary<string, string> RowFields(Func<PermissionFeature, (bool View, bool Edit)> pick, DateOnly? expiresOn)
    {
        var fields = new Dictionary<string, string>();
        if (expiresOn is { } date)
        {
            fields["ExpiresOn"] = date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        }

        for (var i = 0; i < ApiClientService.Features.Count; i++)
        {
            var feature = ApiClientService.Features[i];
            var (view, edit) = pick(feature);
            fields[$"Rows[{i}].Feature"] = $"{(int)feature}";
            fields[$"Rows[{i}].View"] = view ? "true" : "false";
            fields[$"Rows[{i}].Edit"] = edit ? "true" : "false";
            fields[$"Rows[{i}].Cancel"] = "false";
        }

        return fields;
    }

    /// <summary>指定した連携用アカウントとして動く、テスト用のログインユーザー。</summary>
    /// <param name="apiClientId">連携用アカウントの Id。</param>
    private sealed class FixedApiClientUser(int apiClientId) : ICurrentUser
    {
        public string UserName => "api:テスト";

        public bool IsAdministrator => false;

        public int? ApiClientId => apiClientId;
    }
}
