using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Billing;
using BusinessCore.Application.Integration;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Integration;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Permissions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>入金の API（請求先・口座の参照、入金の登録、二重送信の防止、権限、偽造防止トークン）の確認。同じ DB を共有するので、得意先コードと連携名はテストごとに一意にする。</summary>
public class ReceiptsApiTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    /// <summary>リダイレクトを追わない、Cookie を持たない新しいクライアントを作る。</summary>
    /// <returns>クライアント。</returns>
    private HttpClient NewClient() => Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    /// <summary>今日の日付（アプリの時計）。</summary>
    private DateOnly Today => Factory.Services.GetRequiredService<TimeProvider>().Today();

    /// <summary>テストごとに一意の連携名を作る。</summary>
    /// <returns>連携名。</returns>
    private static string UniqueName() => $"入金API-{Guid.NewGuid():N}"[..30];

    /// <summary>入金の権限（照会、登録）と、請求の照会の権限を持つ連携用アカウントのトークンを作る（請求先の一覧は、入金残を含むので、請求の照会も要る）。</summary>
    /// <param name="view">入金の照会を許可するか。</param>
    /// <param name="edit">入金の登録を許可するか。</param>
    /// <returns>発行したトークン。</returns>
    private Task<IssuedApiToken> IssueAsync(bool view = true, bool edit = true)
        => WithAsync(sp =>
        {
            var input = ApiClientInput.Blank();
            input.Name = UniqueName();
            var row = input.Rows.Single(r => r.Feature == PermissionFeature.Receipts);
            (row.View, row.Edit) = (view, edit);
            input.Rows.Single(r => r.Feature == PermissionFeature.Invoices).View = true;
            return sp.GetRequiredService<ApiClientService>().CreateAsync(input);
        });

    /// <summary>掛売りの得意先を作る。</summary>
    /// <param name="code">得意先コード。</param>
    /// <param name="configure">作る前に設定を変える処理。</param>
    /// <returns>作った得意先。</returns>
    private async Task<Customer> CustomerAsync(string code, Action<Customer>? configure = null)
    {
        var customer = new Customer { Code = code, Name = $"API請求先{code}", NameKana = $"ｴｰﾋﾟｰｱｲ{code}", ClosingDayValues = [20] };
        configure?.Invoke(customer);
        await DbAsync(async db =>
        {
            db.Customers.Add(customer);
            return await db.SaveChangesAsync();
        });
        return customer;
    }

    /// <summary>得意先に、今日より前の日付の開始残高を入れる（入金残の基準日が今日なので、入金残に出る）。</summary>
    /// <param name="customerId">得意先の Id。</param>
    /// <param name="billing">請求残高。</param>
    /// <param name="received">切替日までの入金額。</param>
    /// <returns>開始残高の Id。</returns>
    private Task<int> OpeningAsync(int customerId, decimal billing, decimal received)
        => WithAsync(sp => sp.GetRequiredService<OpeningBalanceService>().CreateAsync(new OpeningBalanceInput
        {
            CustomerId = customerId, ClosingDate = new(2026, 3, 20), CutoverDate = new(2026, 3, 31),
            BillingBalance = billing, ReceivedAfterClosing = received, MonthEndBalance = billing + received,
        }));

    /// <summary>入金の区分の Id を返す。</summary>
    /// <param name="behavior">区分の扱い。</param>
    /// <returns>区分の Id。</returns>
    private Task<int> CategoryIdAsync(LineBehavior behavior)
        => DbAsync(db => db.LineCategories.Where(c => c.SlipKind == SlipKind.Receipt && c.Behavior == behavior).Select(c => c.Id).FirstAsync());

    /// <summary>振込の入金1行を、API の形（JSON の項目名）で作る。</summary>
    /// <param name="customerId">得意先の Id。</param>
    /// <param name="amount">金額。</param>
    /// <param name="submissionToken">送信番号。</param>
    /// <returns>本文。</returns>
    private async Task<Dictionary<string, object?>> BodyAsync(int customerId, decimal amount, Guid? submissionToken)
        => new()
        {
            ["submissionToken"] = submissionToken,
            ["customerId"] = customerId,
            ["receiptDate"] = Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            ["note"] = "API",
            ["lines"] = new[]
            {
                new Dictionary<string, object?>
                {
                    ["lineCategoryId"] = await CategoryIdAsync(LineBehavior.BankTransfer),
                    ["amount"] = amount,
                    ["bankAccountId"] = await BankAccountIdAsync(),
                },
            },
        };

    /// <summary>API を呼ぶ。</summary>
    /// <param name="client">クライアント。</param>
    /// <param name="method">HTTP のメソッド。</param>
    /// <param name="url">URL。</param>
    /// <param name="token">Bearer のトークン（なしは null）。</param>
    /// <param name="body">JSON の本文（なしは null）。</param>
    /// <returns>応答。</returns>
    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string url, string? token, object? body = null)
    {
        using var request = new HttpRequestMessage(method, url);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: JsonSerializerOptions.Web);
        }

        return await client.SendAsync(request);
    }

    /// <summary>応答の本文を JSON として読む。</summary>
    /// <param name="response">応答。</param>
    /// <returns>JSON。</returns>
    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    /// <summary>得意先の入金の件数を返す。</summary>
    /// <param name="customerId">得意先の Id。</param>
    /// <returns>件数。</returns>
    private Task<int> ReceiptCountAsync(int customerId) => DbAsync(db => db.Receipts.CountAsync(r => r.CustomerId == customerId));

    /// <summary>請求先の一覧から、コードの一致する1件を探す。</summary>
    /// <param name="list">請求先の一覧（JSON）。</param>
    /// <param name="code">得意先コード。</param>
    /// <returns>見つかった1件（なければ null）。</returns>
    private static JsonElement? Find(JsonElement list, string code)
        => list.EnumerateArray().Select(e => (JsonElement?)e).FirstOrDefault(e => e!.Value.GetProperty("code").GetString() == code);

    [Fact]
    public async Task 請求先の一覧は請求先だけを入金残つきで返す()
    {
        var token = (await IssueAsync()).Token;
        var billed = await CustomerAsync("T-RA01");
        await OpeningAsync(billed.Id, 5_000, 1_000);
        var parent = await CustomerAsync("T-RA02");
        var child = await CustomerAsync("T-RA03", c => c.BillingCustomerId = parent.Id);
        var cash = await CustomerAsync("T-RA04", c => c.SettlementType = SettlementType.Cash);
        // 請求先を後から付けた得意先でも、残高が残っている間は、入金を登録できる相手なので一覧に出る。
        var reattached = await CustomerAsync("T-RA07");
        await OpeningAsync(reattached.Id, 2_000, 0);
        await DbAsync(async db =>
        {
            (await db.Customers.SingleAsync(c => c.Id == reattached.Id)).BillingCustomerId = parent.Id;
            return await db.SaveChangesAsync();
        });
        var inactive = await CustomerAsync("T-RA05", c => c.IsActive = false);
        var inactiveOwing = await CustomerAsync("T-RA06");
        await OpeningAsync(inactiveOwing.Id, 3_000, 0);
        await DbAsync(async db =>
        {
            (await db.Customers.SingleAsync(c => c.Id == inactiveOwing.Id)).IsActive = false;
            return await db.SaveChangesAsync();
        });

        var response = await SendAsync(NewClient(), HttpMethod.Get, "/api/billing-customers", token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString() ?? string.Empty, StringComparison.Ordinal);
        var list = await JsonAsync(response);
        var item = Find(list, "T-RA01")!.Value;
        Assert.Equal(billed.Id, item.GetProperty("id").GetInt32());
        Assert.Equal(billed.Name, item.GetProperty("name").GetString());
        Assert.Equal(billed.NameKana, item.GetProperty("nameKana").GetString());
        Assert.Equal(JsonValueKind.Array, item.GetProperty("aliases").ValueKind);
        Assert.Equal(0, item.GetProperty("aliases").GetArrayLength());
        // 請求残高5,000 − 切替日までの入金1,000。
        Assert.Equal(4_000L, item.GetProperty("balance").GetInt64());
        Assert.NotNull(Find(list, parent.Code));
        Assert.Null(Find(list, child.Code));
        Assert.Null(Find(list, cash.Code));
        Assert.Equal(2_000L, Find(list, reattached.Code)!.Value.GetProperty("balance").GetInt64());
        Assert.Null(Find(list, inactive.Code));
        Assert.Equal(3_000L, Find(list, inactiveOwing.Code)!.Value.GetProperty("balance").GetInt64());
        var codes = list.EnumerateArray().Select(e => e.GetProperty("code").GetString()!).ToList();
        Assert.Equal(codes.Order(StringComparer.Ordinal).ToList(), codes);
    }

    [Fact]
    public async Task 口座の一覧は有効な自社の口座を銀行コードと支店コードつきで返す()
    {
        var token = (await IssueAsync()).Token;
        var accountId = await BankAccountIdAsync();
        var inactiveId = await BankAccountIdAsync(DepositType.Current);
        await DbAsync(async db =>
        {
            (await db.BankAccounts.SingleAsync(a => a.Id == inactiveId)).IsActive = false;
            return await db.SaveChangesAsync();
        });
        try
        {
            var list = await JsonAsync(await SendAsync(NewClient(), HttpMethod.Get, "/api/bank-accounts", token));

            var item = list.EnumerateArray().Single(e => e.GetProperty("id").GetInt32() == accountId);
            Assert.Equal("9999", item.GetProperty("bankCode").GetString());
            Assert.Equal("999", item.GetProperty("branchCode").GetString());
            Assert.Equal("1111111", item.GetProperty("accountNumber").GetString());
            Assert.Equal((int)DepositType.Ordinary, item.GetProperty("depositType").GetInt32());
            Assert.DoesNotContain(list.EnumerateArray(), e => e.GetProperty("id").GetInt32() == inactiveId);
        }
        finally
        {
            await DbAsync(async db =>
            {
                (await db.BankAccounts.SingleAsync(a => a.Id == inactiveId)).IsActive = true;
                return await db.SaveChangesAsync();
            });
        }
    }

    [Fact]
    public async Task 参照のAPIはトークンがなければ401で入金の照会の権限がなければ403()
    {
        var withoutReceipts = await WithAsync(sp =>
        {
            var input = ApiClientInput.Blank();
            input.Name = UniqueName();
            var row = input.Rows.Single(r => r.Feature == PermissionFeature.Customers);
            (row.View, row.Edit) = (true, true);
            return sp.GetRequiredService<ApiClientService>().CreateAsync(input);
        });

        foreach (var url in new[] { "/api/billing-customers", "/api/bank-accounts" })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(NewClient(), HttpMethod.Get, url, null)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(NewClient(), HttpMethod.Get, url, withoutReceipts.Token)).StatusCode);
        }
    }

    [Fact]
    public async Task 入金を登録すると入金と仕訳ができ作成者は連携名になり入金残が減る()
    {
        var issued = await IssueAsync();
        var customer = await CustomerAsync("T-RA10");
        await OpeningAsync(customer.Id, 5_000, 0);

        var response = await SendAsync(NewClient(), HttpMethod.Post, "/api/receipts", issued.Token, await BodyAsync(customer.Id, 1_500, Guid.NewGuid()));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var result = await JsonAsync(response);
        Assert.False(result.GetProperty("alreadyRegistered").GetBoolean());
        var id = result.GetProperty("id").GetInt32();
        var receipt = await DbAsync(db => db.Receipts.Include(r => r.JournalEntry).SingleAsync(r => r.Id == id));
        Assert.Equal(result.GetProperty("receiptNumber").GetString(), receipt.ReceiptNumber);
        Assert.Equal(1_500m, receipt.Total);
        Assert.Equal("api:" + issued.Name, receipt.CreatedBy);
        Assert.NotNull(receipt.JournalEntry);

        var list = await JsonAsync(await SendAsync(NewClient(), HttpMethod.Get, "/api/billing-customers", issued.Token));
        Assert.Equal(3_500L, Find(list, customer.Code)!.Value.GetProperty("balance").GetInt64());
    }

    [Fact]
    public async Task 同じ送信番号の2回目は新しく登録せず登録済みの入金を200で返す()
    {
        var issued = await IssueAsync();
        var customer = await CustomerAsync("T-RA11");
        var submission = Guid.NewGuid();
        var client = NewClient();

        var first = await SendAsync(client, HttpMethod.Post, "/api/receipts", issued.Token, await BodyAsync(customer.Id, 700, submission));
        var second = await SendAsync(client, HttpMethod.Post, "/api/receipts", issued.Token, await BodyAsync(customer.Id, 700, submission));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var a = await JsonAsync(first);
        var b = await JsonAsync(second);
        Assert.Equal(a.GetProperty("id").GetInt32(), b.GetProperty("id").GetInt32());
        Assert.Equal(a.GetProperty("receiptNumber").GetString(), b.GetProperty("receiptNumber").GetString());
        Assert.True(b.GetProperty("alreadyRegistered").GetBoolean());
        Assert.Equal(1, await ReceiptCountAsync(customer.Id));
    }

    [Fact]
    public async Task 同じ送信番号を同時に送っても1件しか登録されない()
    {
        var issued = await IssueAsync();
        var customer = await CustomerAsync("T-RA12");
        var submission = Guid.NewGuid();
        var body = await BodyAsync(customer.Id, 900, submission);

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => SendAsync(NewClient(), HttpMethod.Post, "/api/receipts", issued.Token, body)));

        // 同時に送っても、新しく登録したのは1回だけ（残りは登録済みとして 200）。
        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(5, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        var ids = new HashSet<int>();
        foreach (var response in responses)
        {
            ids.Add((await JsonAsync(response)).GetProperty("id").GetInt32());
        }

        Assert.Single(ids);
        Assert.Equal(1, await ReceiptCountAsync(customer.Id));
    }

    [Fact]
    public async Task 送信番号がなければ400で登録しない()
    {
        var issued = await IssueAsync();
        var customer = await CustomerAsync("T-RA13");

        var response = await SendAsync(NewClient(), HttpMethod.Post, "/api/receipts", issued.Token, await BodyAsync(customer.Id, 500, null));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("submissionToken", await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, await ReceiptCountAsync(customer.Id));
    }

    [Fact]
    public async Task 入力の誤りは400で理由を返し何も登録しない()
    {
        var issued = await IssueAsync();
        var credit = await CustomerAsync("T-RA14");
        var cash = await CustomerAsync("T-RA15", c => c.SettlementType = SettlementType.Cash);
        var client = NewClient();

        // 業務ルールの違反（現金の得意先への入金）。
        var cashResponse = await SendAsync(client, HttpMethod.Post, "/api/receipts", issued.Token, await BodyAsync(cash.Id, 500, Guid.NewGuid()));
        Assert.Equal(HttpStatusCode.BadRequest, cashResponse.StatusCode);
        Assert.Contains("現金の得意先", (await JsonAsync(cashResponse)).GetProperty("detail").GetString(), StringComparison.Ordinal);

        // 入力の形の誤り（明細がない、金額の桁あふれ）。
        var noLines = await BodyAsync(credit.Id, 500, Guid.NewGuid());
        noLines["lines"] = Array.Empty<object>();
        var tooBig = await BodyAsync(credit.Id, 1_000_000_000_000_000m, Guid.NewGuid());

        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(client, HttpMethod.Post, "/api/receipts", issued.Token, noLines)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(client, HttpMethod.Post, "/api/receipts", issued.Token, tooBig)).StatusCode);
        Assert.Equal(0, await ReceiptCountAsync(cash.Id));
        Assert.Equal(0, await ReceiptCountAsync(credit.Id));
    }

    [Fact]
    public async Task 照会だけのトークンでは登録できず403()
    {
        var viewOnly = await IssueAsync(view: true, edit: false);
        var customer = await CustomerAsync("T-RA16");

        var response = await SendAsync(NewClient(), HttpMethod.Post, "/api/receipts", viewOnly.Token, await BodyAsync(customer.Id, 500, Guid.NewGuid()));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(0, await ReceiptCountAsync(customer.Id));
    }

    [Fact]
    public async Task トークンがなければ401で管理者のCookieと正しい偽造防止トークンがあっても登録できない()
    {
        var customer = await CustomerAsync("T-RA17");
        var body = await BodyAsync(customer.Id, 500, Guid.NewGuid());
        var admin = NewClient();
        await admin.DemoLoginAsync("admin@demo.local");
        var (_, antiforgery) = await admin.GetFormAsync("/");

        var anonymous = await SendAsync(NewClient(), HttpMethod.Post, "/api/receipts", null, body);
        using var cookieRequest = new HttpRequestMessage(HttpMethod.Post, "/api/receipts") { Content = JsonContent.Create(body, options: JsonSerializerOptions.Web) };
        cookieRequest.Headers.Add("RequestVerificationToken", antiforgery);
        var cookieOnly = await admin.SendAsync(cookieRequest);

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, cookieOnly.StatusCode);
        Assert.Equal(0, await ReceiptCountAsync(customer.Id));
    }

    [Fact]
    public async Task Cookieでログイン済みでも不正なBearerを付けた登録は401()
    {
        var customer = await CustomerAsync("T-RA19");
        var admin = NewClient();
        await admin.DemoLoginAsync("admin@demo.local");

        var response = await SendAsync(admin, HttpMethod.Post, "/api/receipts", ApiToken.Generate(), await BodyAsync(customer.Id, 500, Guid.NewGuid()));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, await ReceiptCountAsync(customer.Id));
    }

    [Fact]
    public async Task Bearerを付けても画面のPOSTは偽造防止トークンを求められる()
    {
        var issued = await IssueAsync();
        var customer = await CustomerAsync("T-RA18");
        var client = NewClient();
        await client.DemoLoginAsync("admin@demo.local");
        var categoryId = await CategoryIdAsync(LineBehavior.BankTransfer);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/Receipts/Create");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", issued.Token);
        request.Content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["CustomerId"] = $"{customer.Id}",
            ["ReceiptDate"] = Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            ["Lines[0].LineCategoryId"] = $"{categoryId}",
            ["Lines[0].Amount"] = "500",
            ["Lines[0].BankAccountId"] = $"{await BankAccountIdAsync()}",
        });

        var response = await client.SendAsync(request);

        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{response.StatusCode} {response.Headers.Location}");
        Assert.Equal(0, await ReceiptCountAsync(customer.Id));
    }

    [Fact]
    public async Task 同じ送信番号で別の内容を送ると409で登録済みの入金は変わらない()
    {
        var issued = await IssueAsync();
        var customer = await CustomerAsync("T-RA20");
        var other = await CustomerAsync("T-RA21");
        var submission = Guid.NewGuid();
        var client = NewClient();
        Assert.Equal(HttpStatusCode.Created, (await SendAsync(client, HttpMethod.Post, "/api/receipts", issued.Token, await BodyAsync(customer.Id, 700, submission))).StatusCode);

        var otherAmount = await SendAsync(client, HttpMethod.Post, "/api/receipts", issued.Token, await BodyAsync(customer.Id, 800, submission));
        var otherCustomer = await SendAsync(client, HttpMethod.Post, "/api/receipts", issued.Token, await BodyAsync(other.Id, 700, submission));

        Assert.Equal(HttpStatusCode.Conflict, otherAmount.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, otherCustomer.StatusCode);
        Assert.Contains("別の内容", (await JsonAsync(otherAmount)).GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.Equal(1, await ReceiptCountAsync(customer.Id));
        Assert.Equal(0, await ReceiptCountAsync(other.Id));
    }

    [Fact]
    public async Task 空の送信番号と空の明細行は400で登録しない()
    {
        var issued = await IssueAsync();
        var customer = await CustomerAsync("T-RA22");
        var client = NewClient();

        var empty = await SendAsync(client, HttpMethod.Post, "/api/receipts", issued.Token, await BodyAsync(customer.Id, 500, Guid.Empty));
        var nullLine = await BodyAsync(customer.Id, 500, Guid.NewGuid());
        nullLine["lines"] = new object?[] { null };

        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(client, HttpMethod.Post, "/api/receipts", issued.Token, nullLine)).StatusCode);
        Assert.Equal(0, await ReceiptCountAsync(customer.Id));
    }

    [Fact]
    public async Task 受注など別の種類で使った送信番号を入金で送ると400で理由を返す()
    {
        var issued = await IssueAsync();
        var customer = await CustomerAsync("T-RA23");
        var submission = Guid.NewGuid();
        await DbAsync(async db =>
        {
            db.SubmissionRecords.Add(new SubmissionRecord { Token = submission, Kind = SubmissionKind.SalesOrder, DocumentNumber = "SO-DUMMY" });
            return await db.SaveChangesAsync();
        });

        var response = await SendAsync(NewClient(), HttpMethod.Post, "/api/receipts", issued.Token, await BodyAsync(customer.Id, 500, submission));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("別の種類", (await JsonAsync(response)).GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.Equal(0, await ReceiptCountAsync(customer.Id));
    }

    [Fact]
    public async Task 無効にした口座を指定した登録は400()
    {
        var issued = await IssueAsync();
        var customer = await CustomerAsync("T-RA24");
        var body = await BodyAsync(customer.Id, 500, Guid.NewGuid());
        var inactiveId = await BankAccountIdAsync(DepositType.Current);
        ((Dictionary<string, object?>[])body["lines"]!)[0]["bankAccountId"] = inactiveId;
        await DbAsync(async db =>
        {
            (await db.BankAccounts.SingleAsync(a => a.Id == inactiveId)).IsActive = false;
            return await db.SaveChangesAsync();
        });
        try
        {
            var response = await SendAsync(NewClient(), HttpMethod.Post, "/api/receipts", issued.Token, body);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(0, await ReceiptCountAsync(customer.Id));
        }
        finally
        {
            await DbAsync(async db =>
            {
                (await db.BankAccounts.SingleAsync(a => a.Id == inactiveId)).IsActive = true;
                return await db.SaveChangesAsync();
            });
        }
    }

    [Fact]
    public async Task 請求先の一覧は入金の照会だけでなく請求の照会も必要()
    {
        var receiptsOnly = await WithAsync(sp =>
        {
            var input = ApiClientInput.Blank();
            input.Name = UniqueName();
            input.Rows.Single(r => r.Feature == PermissionFeature.Receipts).View = true;
            return sp.GetRequiredService<ApiClientService>().CreateAsync(input);
        });

        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(NewClient(), HttpMethod.Get, "/api/billing-customers", receiptsOnly.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(NewClient(), HttpMethod.Get, "/api/bank-accounts", receiptsOnly.Token)).StatusCode);
    }

    [Fact]
    public async Task 登録した入金は月次残高にも反映され仕訳と食い違わない()
    {
        var issued = await IssueAsync();
        var customer = await CustomerAsync("T-RA25");

        Assert.Equal(HttpStatusCode.Created, (await SendAsync(NewClient(), HttpMethod.Post, "/api/receipts", issued.Token, await BodyAsync(customer.Id, 1_200, Guid.NewGuid()))).StatusCode);

        Assert.Empty(await Factory.MonthlyBalanceMismatchesAsync());
    }

    [Fact]
    public async Task APIの想定外の例外はHTMLではなくProblemDetailsの500で返す()
    {
        var issued = await IssueAsync();
        using var broken = Factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddScoped<ReceiptReferenceService>(_ => throw new InvalidOperationException("テスト用の障害")))).CreateClient();

        var response = await SendAsync(broken, HttpMethod.Get, "/api/bank-accounts", issued.Token);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("テスト用の障害", body, StringComparison.Ordinal);
        Assert.DoesNotContain("<html", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task 入金の区分の一覧は有効な区分を扱いつきで返し照会の権限がなければ拒否する()
    {
        var token = (await IssueAsync()).Token;
        var noView = (await IssueAsync(view: false, edit: false)).Token;

        var response = await SendAsync(NewClient(), HttpMethod.Get, "/api/receipt-categories", token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var list = (await JsonAsync(response)).EnumerateArray().ToList();
        var transfer = list.First(e => e.GetProperty("behavior").GetInt32() == (int)LineBehavior.BankTransfer);
        Assert.Equal(await CategoryIdAsync(LineBehavior.BankTransfer), transfer.GetProperty("id").GetInt32());
        Assert.Contains(list, e => e.GetProperty("behavior").GetInt32() == (int)LineBehavior.BankFee);
        Assert.Equal(list.Select(e => e.GetProperty("code").GetString()).Order(StringComparer.Ordinal), list.Select(e => e.GetProperty("code").GetString()));
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(NewClient(), HttpMethod.Get, "/api/receipt-categories", noView)).StatusCode);
    }

    [Fact]
    public async Task 入金の値引きは税額0の区分を選べて未定義の税区分は400で断る()
    {
        var issued = await IssueAsync();
        var customer = await CustomerAsync("T-RA90");
        await OpeningAsync(customer.Id, 5_500, 0);
        var discount = await CategoryIdAsync(LineBehavior.ReceiptDiscount);

        async Task<HttpResponseMessage> PostAsync(int taxCategory)
            => await SendAsync(NewClient(), HttpMethod.Post, "/api/receipts", issued.Token, new Dictionary<string, object?>
            {
                ["submissionToken"] = Guid.NewGuid(),
                ["customerId"] = customer.Id,
                ["receiptDate"] = Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                ["lines"] = new[] { new Dictionary<string, object?> { ["lineCategoryId"] = discount, ["amount"] = 1_100, ["taxCategory"] = taxCategory } },
            });

        // 輸出免税（3）は、金額に含まれる消費税を戻さない（税額0）。標準税率（1）は、1,100円のうち100円。
        var exported = await PostAsync(3);
        Assert.Equal(HttpStatusCode.Created, exported.StatusCode);
        var standard = await PostAsync(1);
        Assert.Equal(HttpStatusCode.Created, standard.StatusCode);
        var taxes = await DbAsync(db => db.Receipts.Where(r => r.CustomerId == customer.Id)
            .SelectMany(r => r.Lines).OrderBy(l => l.Id).Select(l => new { l.TaxCategory, l.TaxAmount }).ToListAsync());
        Assert.Equal([(Domain.Tax.TaxCategory.ExportExempt, 0m), (Domain.Tax.TaxCategory.Standard, 100m)], taxes.Select(t => (t.TaxCategory!.Value, t.TaxAmount)));

        // 未定義の値（99）は、400 で、入金は増えない。
        var bad = await PostAsync(99);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains("税区分が正しくありません", (await JsonAsync(bad)).GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.Equal(2, await DbAsync(db => db.Receipts.CountAsync(r => r.CustomerId == customer.Id)));
    }
}
