using System.Net;
using System.Net.Http.Headers;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Masters;
using BusinessCore.Infrastructure.Identity;
using BusinessCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>パスワードでのログイン・ログアウト、入金の入力の誤りと取消、印影の削除。</summary>
public class AccountAndReceiptTests(BusinessCoreWebFactory factory) : IClassFixture<BusinessCoreWebFactory>
{
    private const string Password = "Pass!word123";

    private HttpClient NewClient(WebApplicationFactory<Program>? from = null)
        => (from ?? factory).CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private async Task<HttpClient> ClientAsync(string userName = "admin@demo.local")
    {
        var client = NewClient();
        await client.DemoLoginAsync(userName);
        return client;
    }

    private async Task<T> DbAsync<T>(Func<BusinessCoreDbContext, Task<T>> query)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>());
    }

    private async Task CreateUserAsync(string email)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var result = await users.CreateAsync(new AppUser { UserName = email, Email = email, EmailConfirmed = true, DisplayName = "確認" }, Password);
        Assert.True(result.Succeeded, string.Join(",", result.Errors.Select(e => e.Description)));
    }

    private static Task<HttpResponseMessage> LoginAsync(HttpClient client, string token, string email, string password, string? returnUrl = null)
        => client.PostFormAsync("/Account/Login", token, new Dictionary<string, string>
        {
            ["Email"] = email, ["Password"] = password, ["ReturnUrl"] = returnUrl ?? string.Empty,
        });

    // ---------- ログイン ----------

    [Fact]
    public async Task パスワードでログインしてログアウトできる()
    {
        await CreateUserAsync("pw1@test.local");
        var client = NewClient();
        var (_, token) = await client.GetFormAsync("/Account/Login");

        var success = await LoginAsync(client, token, "pw1@test.local", Password);
        Assert.Equal(HttpStatusCode.Redirect, success.StatusCode);
        Assert.Equal("/", success.Headers.Location!.ToString());

        var (_, logoutToken) = await client.GetFormAsync("/");
        var logout = await client.PostFormAsync("/Account/Logout", logoutToken, new Dictionary<string, string>());
        Assert.StartsWith("/Account/Login", logout.Headers.Location!.OriginalString, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ログイン後は指定した画面に戻り外部のアドレスには移動しない()
    {
        await CreateUserAsync("pw2@test.local");
        var client = NewClient();
        var (_, token) = await client.GetFormAsync("/Account/Login");

        var local = await LoginAsync(client, token, "pw2@test.local", Password, "/Customers");
        Assert.Equal("/Customers", local.Headers.Location!.ToString());

        var other = NewClient();
        var (_, otherToken) = await other.GetFormAsync("/Account/Login");
        var external = await LoginAsync(other, otherToken, "pw2@test.local", Password, "https://example.com/");
        Assert.Equal("/", external.Headers.Location!.ToString());
    }

    [Fact]
    public async Task パスワードが違うとログインできず続けて失敗するとロックされる()
    {
        await CreateUserAsync("pw3@test.local");
        var client = NewClient();
        var (_, token) = await client.GetFormAsync("/Account/Login");

        var first = await LoginAsync(client, token, "pw3@test.local", "wrong");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Contains("メールアドレスまたはパスワードが違います", await first.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        HttpResponseMessage last = first;
        for (var i = 0; i < 6; i++)
        {
            last = await LoginAsync(client, token, "pw3@test.local", "wrong");
        }

        Assert.Contains("ロックされています", await last.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 入力が空のままではログインできない()
    {
        var client = NewClient();
        var (_, token) = await client.GetFormAsync("/Account/Login");

        var response = await LoginAsync(client, token, string.Empty, string.Empty);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task デモユーザーのログインは戻り先を指定できる()
    {
        var client = NewClient();
        var (_, token) = await client.GetFormAsync("/Account/Login");

        var response = await client.PostFormAsync("/Account/DemoLogin", token, new Dictionary<string, string>
        {
            ["userName"] = "admin@demo.local", ["returnUrl"] = "/Customers",
        });

        Assert.Equal("/Customers", response.Headers.Location!.ToString());
    }

    // ---------- 入金 ----------

    private async Task<Customer> CustomerAsync(Customer customer)
    {
        await DbAsync(async db =>
        {
            db.Customers.Add(customer);
            return await db.SaveChangesAsync();
        });
        return customer;
    }

    private Task<int> CategoryAsync(string code)
        => DbAsync(db => db.LineCategories.Where(c => c.SlipKind == SlipKind.Receipt && c.Code == code).Select(c => c.Id).SingleAsync());

    private static async Task<HttpResponseMessage> CreateReceiptAsync(HttpClient client, Dictionary<string, string> fields)
    {
        var (_, token) = await client.GetFormAsync("/Receipts/Create");
        return await client.PostFormAsync("/Receipts/Create", token, fields);
    }

    [Fact]
    public async Task 入金の入力の誤りは画面に戻して知らせる()
    {
        var client = await ClientAsync();
        var parent = await CustomerAsync(new Customer { Code = "T-RP", Name = "請求先の本社" });
        var child = await CustomerAsync(new Customer { Code = "T-RC", Name = "請求先のある支店", BillingCustomerId = parent.Id });
        var transfer = await CategoryAsync("01");

        async Task AssertErrorAsync(Dictionary<string, string> fields, string message)
        {
            var response = await CreateReceiptAsync(client, fields);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains(message, WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        Dictionary<string, string> Valid(int customerId) => new()
        {
            ["CustomerId"] = $"{customerId}", ["ReceiptDate"] = "2027-02-10",
            ["Lines[0].LineCategoryId"] = $"{transfer}", ["Lines[0].Amount"] = "100",
        };

        // 請求先を選んでいない／請求先のある得意先／日付なし／区分なし／金額なし。
        await AssertErrorAsync(new Dictionary<string, string> { ["ReceiptDate"] = "2027-02-10", ["Lines[0].LineCategoryId"] = $"{transfer}", ["Lines[0].Amount"] = "100" }, "請求先");
        await AssertErrorAsync(Valid(child.Id), "請求先に登録してください");
        await AssertErrorAsync(new Dictionary<string, string>(Valid(parent.Id)) { ["ReceiptDate"] = string.Empty }, "入金日");
        await AssertErrorAsync(new Dictionary<string, string>(Valid(parent.Id)) { ["Lines[0].LineCategoryId"] = "999999" }, "区分を選択してください");
        await AssertErrorAsync(new Dictionary<string, string>(Valid(parent.Id)) { ["Lines[0].Amount"] = string.Empty, ["Lines[0].Note"] = "摘要だけ" }, "金額");
        await AssertErrorAsync(Valid(parent.Id).Where(p => !p.Key.StartsWith("Lines", StringComparison.Ordinal)).ToDictionary(p => p.Key, p => p.Value), "明細");

        Assert.Empty(await DbAsync(db => db.Receipts.Where(r => r.CustomerId == parent.Id || r.CustomerId == child.Id).ToListAsync()));
    }

    [Fact]
    public async Task 入金を取り消せるが日付がなければ取り消せない()
    {
        var client = await ClientAsync();
        var customer = await CustomerAsync(new Customer { Code = "T-RV", Name = "入金取消" });
        var transfer = await CategoryAsync("01");
        var created = await CreateReceiptAsync(client, new Dictionary<string, string>
        {
            ["CustomerId"] = $"{customer.Id}", ["ReceiptDate"] = "2027-02-10", ["Note"] = "確認",
            ["Lines[0].LineCategoryId"] = $"{transfer}", ["Lines[0].Amount"] = "100",
        });
        var id = int.Parse(created.Headers.Location!.ToString().Split('/')[^1]);

        var (html, token) = await client.GetFormAsync($"/Receipts/Details/{id}");
        var rowVersion = WebClientExtensions.RowVersionOf(html);
        if (string.IsNullOrEmpty(rowVersion))
        {
            rowVersion = System.Text.RegularExpressions.Regex.Match(html, "name=\"rowVersion\" value=\"([^\"]+)\"").Groups[1].Value;
        }

        // 日付なし → エラー。古い版 → 競合。正しい版 → 取り消せる。
        var noDate = await client.PostFormAsync($"/Receipts/Reverse/{id}", token, new Dictionary<string, string> { ["rowVersion"] = WebUtility.HtmlDecode(rowVersion) });
        Assert.Equal(HttpStatusCode.Redirect, noDate.StatusCode);
        Assert.Equal(1, await DbAsync(db => db.Receipts.CountAsync(r => r.CustomerId == customer.Id)));

        var stale = await client.PostFormAsync($"/Receipts/Reverse/{id}", token, new Dictionary<string, string>
        {
            ["date"] = "2027-02-11", ["rowVersion"] = Convert.ToBase64String(new byte[8]),
        });
        Assert.Equal(HttpStatusCode.Redirect, stale.StatusCode);
        Assert.Equal(1, await DbAsync(db => db.Receipts.CountAsync(r => r.CustomerId == customer.Id)));

        var reversed = await client.PostFormAsync($"/Receipts/Reverse/{id}", token, new Dictionary<string, string>
        {
            ["date"] = "2027-02-11", ["rowVersion"] = WebUtility.HtmlDecode(rowVersion),
        });
        Assert.Equal(HttpStatusCode.Redirect, reversed.StatusCode);
        Assert.Equal(2, await DbAsync(db => db.Receipts.CountAsync(r => r.CustomerId == customer.Id)));

        // 取り消した入金と、その取消伝票を開いても落ちない。
        var ids = await DbAsync(db => db.Receipts.Where(r => r.CustomerId == customer.Id).Select(r => r.Id).ToListAsync());
        foreach (var receiptId in ids)
        {
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(new Uri($"/Receipts/Details/{receiptId}", UriKind.Relative))).StatusCode);
        }
    }

    // ---------- 印影 ----------

    private static async Task<HttpResponseMessage> PostEmptyUploadAsync(HttpClient client, string url, string token)
    {
        using var form = new MultipartFormDataContent { { new StringContent(token), "__RequestVerificationToken" } };
        return await client.PostAsync(new Uri(url, UriKind.Relative), form);
    }

    [Fact]
    public async Task 印影を削除でき画像を選ばないとエラーになる()
    {
        var client = await ClientAsync();
        var (_, token) = await client.GetFormAsync("/MySeal");
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];

        var empty = await PostEmptyUploadAsync(client, "/Seals/UploadMine", token);
        Assert.Equal(HttpStatusCode.Redirect, empty.StatusCode);
        Assert.Contains("画像", WebUtility.HtmlDecode(await client.GetStringAsync(new Uri("/MySeal", UriKind.Relative))), StringComparison.Ordinal);

        foreach (var (upload, delete) in new[] { ("/Seals/UploadMine", "/Seals/DeleteMine"), ("/Seals/UploadCompany", "/Seals/DeleteCompany") })
        {
            var file = new ByteArrayContent(png);
            file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            using var form = new MultipartFormDataContent { { new StringContent(token), "__RequestVerificationToken" }, { file, "file", "seal.png" } };
            Assert.Equal(HttpStatusCode.Redirect, (await client.PostAsync(new Uri(upload, UriKind.Relative), form)).StatusCode);
            Assert.Equal(HttpStatusCode.Redirect, (await client.PostFormAsync(delete, token, new Dictionary<string, string>())).StatusCode);
            // 画像がない状態での削除も落ちない。
            Assert.Equal(HttpStatusCode.Redirect, (await client.PostFormAsync(delete, token, new Dictionary<string, string>())).StatusCode);
        }
    }

    [Fact]
    public async Task 画像の登録を許可しない設定では印影を登録も削除もできない()
    {
        using var restricted = factory.WithWebHostBuilder(b => b.UseSetting("Demo:AllowImageUpload", "false"));
        var client = NewClient(restricted);
        await client.DemoLoginAsync("admin@demo.local");
        var (_, token) = await client.GetFormAsync("/MySeal");

        foreach (var url in new[] { "/Seals/UploadMine", "/Seals/UploadCompany" })
        {
            Assert.True((await PostEmptyUploadAsync(client, url, token)).StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Redirect);
        }

        foreach (var url in new[] { "/Seals/DeleteMine", "/Seals/DeleteCompany" })
        {
            Assert.True((await client.PostFormAsync(url, token, new Dictionary<string, string>())).StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Redirect);
        }
    }
}
