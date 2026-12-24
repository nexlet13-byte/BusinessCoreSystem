using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using BusinessCore.Application.Billing;
using BusinessCore.Application.Integration;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Permissions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>未消込の入金（バッチが預ける API、一覧、確定、却下、振込名義の記憶）の確認。同じ DB を共有するので、得意先コード・連携名・振込人名はテストごとに一意にする。</summary>
public partial class UnmatchedReceiptsTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    /// <summary>リダイレクトを追わない新しいクライアントを作る。</summary>
    /// <returns>クライアント。</returns>
    private HttpClient NewClient() => Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    /// <summary>管理者でログインしたクライアントを作る。</summary>
    /// <returns>クライアント。</returns>
    private async Task<HttpClient> AdminAsync()
    {
        var client = NewClient();
        await client.DemoLoginAsync("admin@demo.local");
        return client;
    }

    /// <summary>テストごとに一意の文字列を作る。</summary>
    /// <param name="prefix">先頭の文字列。</param>
    /// <returns>一意の文字列。</returns>
    private static string Unique(string prefix) => $"{prefix}{Guid.NewGuid():N}"[..Math.Min(20, prefix.Length + 12)];

    /// <summary>入金の権限（照会、登録）と、請求の照会の権限を持つ連携用アカウントのトークンを作る。</summary>
    /// <param name="edit">入金の登録を許可するか。</param>
    /// <returns>発行したトークン。</returns>
    private Task<IssuedApiToken> IssueAsync(bool edit = true)
        => WithAsync(sp =>
        {
            var input = ApiClientInput.Blank();
            input.Name = $"未消込-{Guid.NewGuid():N}"[..30];
            var row = input.Rows.Single(r => r.Feature == PermissionFeature.Receipts);
            (row.View, row.Edit) = (true, edit);
            input.Rows.Single(r => r.Feature == PermissionFeature.Invoices).View = true;
            return sp.GetRequiredService<ApiClientService>().CreateAsync(input);
        });

    /// <summary>掛売りの得意先を作る。</summary>
    /// <returns>作った得意先。</returns>
    private async Task<Customer> CustomerAsync(bool exportTrade = false)
    {
        var code = $"U{Guid.NewGuid():N}"[..9];
        var customer = new Customer { Code = code, Name = $"未消込請求先{code}", NameKana = $"ﾐｼｮｳｺﾞ{code}", ClosingDayValues = [20], IsExportTrade = exportTrade };
        await DbAsync(async db =>
        {
            db.Customers.Add(customer);
            return await db.SaveChangesAsync();
        });
        return customer;
    }

    /// <summary>入金の振込の区分の Id を返す（確定の画面が使う区分と同じ）。</summary>
    /// <returns>区分の Id。</returns>
    private Task<int> TransferCategoryIdAsync()
        => DbAsync(db => db.LineCategories.Where(c => c.SlipKind == SlipKind.Receipt && c.Behavior == LineBehavior.BankTransfer && c.IsActive).OrderBy(c => c.Code).Select(c => c.Id).FirstAsync());

    /// <summary>預ける内容を、API の形（JSON の項目名）で作る。</summary>
    /// <param name="token">送信番号。</param>
    /// <param name="payer">振込人名。</param>
    /// <param name="amount">金額。</param>
    /// <param name="candidateId">候補の請求先。</param>
    /// <param name="normalized">正規化した振込人名（指定しなければ、振込人名の大文字）。</param>
    /// <returns>本文。</returns>
    private async Task<Dictionary<string, object?>> DepositBodyAsync(Guid token, string payer, decimal amount = 12_345, int? candidateId = null, string? normalized = null)
        => new()
        {
            ["submissionToken"] = token,
            ["source"] = "テスト銀行-普通-0001",
            ["lineNo"] = 7,
            ["receiptDate"] = "2027-02-10",
            ["amount"] = amount,
            ["payerName"] = payer,
            ["normalizedName"] = normalized ?? payer.ToUpperInvariant(),
            ["candidateCustomerId"] = candidateId,
            ["bankAccountId"] = await BankAccountIdAsync(),
            ["reason"] = "候補が複数",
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

    /// <summary>預けて、預けた行の Id を返す（成功を確認する）。</summary>
    /// <param name="token">API のトークン。</param>
    /// <param name="body">本文。</param>
    /// <returns>未消込の入金の Id。</returns>
    private async Task<int> DepositAsync(string token, Dictionary<string, object?> body)
    {
        var response = await SendAsync(NewClient(), HttpMethod.Post, "/api/unmatched-receipts", token, body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await JsonAsync(response)).GetProperty("id").GetInt32();
    }

    /// <summary>未消込の入金を1件読む。</summary>
    /// <param name="id">Id。</param>
    /// <returns>未消込の入金。</returns>
    private Task<UnmatchedReceipt> RowAsync(int id) => DbAsync(db => db.UnmatchedReceipts.AsNoTracking().SingleAsync(r => r.Id == id));

    /// <summary>確定の画面を開いて、送信する項目（送信番号を含む）を作る。</summary>
    /// <param name="client">クライアント。</param>
    /// <param name="id">未消込の入金の Id。</param>
    /// <param name="customerId">請求先の Id。</param>
    /// <param name="remember">振込名義を覚えるか。</param>
    /// <param name="tamperedToken">画面の送信番号の代わりに送る値（書き換えの確認用。なければ画面のまま）。</param>
    /// <param name="openedForm">すでに開いてある画面の偽造防止トークンと送信番号（同じ画面を2回送る確認用。なければ、画面を開く）。</param>
    /// <returns>確定の POST の応答。</returns>
    private async Task<HttpResponseMessage> ConfirmAsync(HttpClient client, int id, int customerId, bool remember, Guid? tamperedToken = null, (string Token, string Submission)? openedForm = null)
    {
        var (token, submission) = openedForm ?? await OpenConfirmFormAsync(client, id);
        var fields = new Dictionary<string, string>
        {
            ["SubmissionToken"] = tamperedToken?.ToString() ?? submission,
            ["UnmatchedReceiptId"] = $"{id}",
            ["CustomerId"] = $"{customerId}",
            ["ReceiptDate"] = "2027-02-10",
            ["Lines[0].LineCategoryId"] = $"{await TransferCategoryIdAsync()}",
            ["Lines[0].Amount"] = "12345",
            ["Lines[0].BankAccountId"] = $"{await BankAccountIdAsync()}",
        };
        if (remember)
        {
            fields["RememberPayerName"] = "true";
        }

        return await client.PostFormAsync("/Receipts/Create", token, fields);
    }

    /// <summary>確定の画面を開いて、偽造防止トークンと送信番号を取り出す。</summary>
    /// <param name="client">クライアント。</param>
    /// <param name="id">未消込の入金の Id。</param>
    /// <returns>偽造防止トークンと送信番号。</returns>
    private static async Task<(string Token, string Submission)> OpenConfirmFormAsync(HttpClient client, int id)
    {
        var (html, token) = await client.GetFormAsync($"/Receipts/Create?unmatchedId={id}");
        return (token, SubmissionTokenRegex().Match(html).Groups[1].Value);
    }

    /// <summary>確定の画面の送信番号の項目から値を取り出す正規表現。</summary>
    /// <returns>正規表現。</returns>
    [GeneratedRegex("name=\"SubmissionToken\" value=\"([0-9a-fA-F-]+)\"")]
    private static partial Regex SubmissionTokenRegex();

    [Fact]
    public async Task 預けると未確定で保存され同じ送信番号の2回目は新しく預けない()
    {
        var token = (await IssueAsync()).Token;
        var customer = await CustomerAsync();
        var submission = Guid.NewGuid();
        var body = await DepositBodyAsync(submission, Unique("ﾔﾏﾀﾞ"), candidateId: customer.Id);

        var first = await SendAsync(NewClient(), HttpMethod.Post, "/api/unmatched-receipts", token, body);
        var second = await SendAsync(NewClient(), HttpMethod.Post, "/api/unmatched-receipts", token, body);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var firstJson = await JsonAsync(first);
        var secondJson = await JsonAsync(second);
        Assert.False(firstJson.GetProperty("alreadyDeposited").GetBoolean());
        Assert.True(secondJson.GetProperty("alreadyDeposited").GetBoolean());
        Assert.Equal(firstJson.GetProperty("id").GetInt32(), secondJson.GetProperty("id").GetInt32());
        var row = await RowAsync(firstJson.GetProperty("id").GetInt32());
        Assert.Equal(UnmatchedReceiptStatus.Pending, row.Status);
        Assert.Equal(12_345m, row.Amount);
        Assert.Equal(customer.Id, row.CandidateCustomerId);
        Assert.Equal(1, await DbAsync(db => db.UnmatchedReceipts.CountAsync(r => r.SubmissionToken == submission)));
    }

    [Fact]
    public async Task 預ける内容の誤りと別の内容の同じ送信番号と権限と認証を判定する()
    {
        var token = (await IssueAsync()).Token;
        var viewOnly = (await IssueAsync(edit: false)).Token;
        var submission = Guid.NewGuid();
        var payer = Unique("ﾀﾅｶ");
        await DepositAsync(token, await DepositBodyAsync(submission, payer));

        var different = await SendAsync(NewClient(), HttpMethod.Post, "/api/unmatched-receipts", token, await DepositBodyAsync(submission, payer, amount: 99));
        var empty = await SendAsync(NewClient(), HttpMethod.Post, "/api/unmatched-receipts", token, await DepositBodyAsync(Guid.Empty, payer));
        var zero = await SendAsync(NewClient(), HttpMethod.Post, "/api/unmatched-receipts", token, await DepositBodyAsync(Guid.NewGuid(), payer, amount: 0));
        var noToken = await SendAsync(NewClient(), HttpMethod.Post, "/api/unmatched-receipts", null, await DepositBodyAsync(Guid.NewGuid(), payer));
        var forbidden = await SendAsync(NewClient(), HttpMethod.Post, "/api/unmatched-receipts", viewOnly, await DepositBodyAsync(Guid.NewGuid(), payer));

        Assert.Equal(HttpStatusCode.Conflict, different.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, zero.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, noToken.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public async Task 画面では預けられない()
    {
        var admin = await AdminAsync();
        var body = await DepositBodyAsync(Guid.NewGuid(), Unique("ｻﾄｳ"));

        var response = await SendAsync(admin, HttpMethod.Post, "/api/unmatched-receipts", null, body);

        Assert.NotEqual(HttpStatusCode.Created, response.StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task 入金として登録済みの送信番号は預けずに登録済みとして返す()
    {
        var token = (await IssueAsync()).Token;
        var customer = await CustomerAsync();
        var submission = Guid.NewGuid();
        var register = await SendAsync(NewClient(), HttpMethod.Post, "/api/receipts", token, new Dictionary<string, object?>
        {
            ["submissionToken"] = submission,
            ["customerId"] = customer.Id,
            ["receiptDate"] = "2027-02-10",
            ["lines"] = new[]
            {
                new Dictionary<string, object?>
                {
                    ["lineCategoryId"] = await TransferCategoryIdAsync(),
                    ["amount"] = 12_345,
                    ["bankAccountId"] = await BankAccountIdAsync(),
                },
            },
        });
        Assert.Equal(HttpStatusCode.Created, register.StatusCode);

        var deposit = await SendAsync(NewClient(), HttpMethod.Post, "/api/unmatched-receipts", token, await DepositBodyAsync(submission, Unique("ｲﾄｳ")));
        var different = await DepositBodyAsync(submission, Unique("ｲﾄｳ"));
        different["receiptDate"] = "2027-03-11";
        var mismatch = await SendAsync(NewClient(), HttpMethod.Post, "/api/unmatched-receipts", token, different);

        // 登録済みの送信番号（流し直しで、入金残が減って「迷う」判定になった明細）は、預けずに「登録済み」として返す。入金日が違えば別の内容。
        Assert.Equal(HttpStatusCode.OK, deposit.StatusCode);
        var json = await JsonAsync(deposit);
        Assert.True(json.GetProperty("alreadyRegistered").GetBoolean());
        Assert.False(json.GetProperty("alreadyDeposited").GetBoolean());
        Assert.StartsWith("R", json.GetProperty("receiptNumber").GetString(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Conflict, mismatch.StatusCode);
        Assert.Equal(0, await DbAsync(db => db.UnmatchedReceipts.CountAsync(r => r.SubmissionToken == submission)));
    }

    [Fact]
    public async Task 預けたあとで同じ送信番号を入金のAPIで登録すると確定になる()
    {
        var token = (await IssueAsync()).Token;
        var customer = await CustomerAsync();
        var submission = Guid.NewGuid();
        var id = await DepositAsync(token, await DepositBodyAsync(submission, Unique("ﾅｶﾑﾗ")));

        var register = await SendAsync(NewClient(), HttpMethod.Post, "/api/receipts", token, new Dictionary<string, object?>
        {
            ["submissionToken"] = submission,
            ["customerId"] = customer.Id,
            ["receiptDate"] = "2027-02-10",
            ["lines"] = new[]
            {
                new Dictionary<string, object?>
                {
                    ["lineCategoryId"] = await TransferCategoryIdAsync(),
                    ["amount"] = 12_345,
                    ["bankAccountId"] = await BankAccountIdAsync(),
                },
            },
        });

        Assert.Equal(HttpStatusCode.Created, register.StatusCode);
        var row = await RowAsync(id);
        Assert.Equal(UnmatchedReceiptStatus.Confirmed, row.Status);
        Assert.Equal((await JsonAsync(register)).GetProperty("id").GetInt32(), row.ReceiptId);
    }

    [Fact]
    public async Task 画面で確定すると入金が登録され振込名義が覚えられAPIの一覧に出る()
    {
        var token = (await IssueAsync()).Token;
        var admin = await AdminAsync();
        var customer = await CustomerAsync();
        var payer = Unique("ｽｽﾞｷ");
        var id = await DepositAsync(token, await DepositBodyAsync(Guid.NewGuid(), payer, candidateId: customer.Id));

        var response = await ConfirmAsync(admin, id, customer.Id, remember: true);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/UnmatchedReceipts", response.Headers.Location?.OriginalString, StringComparison.Ordinal);
        var row = await RowAsync(id);
        Assert.Equal(UnmatchedReceiptStatus.Confirmed, row.Status);
        Assert.NotNull(row.ReceiptId);
        var receipt = await DbAsync(db => db.Receipts.AsNoTracking().SingleAsync(r => r.Id == row.ReceiptId));
        Assert.Equal(customer.Id, receipt.CustomerId);
        var alias = await DbAsync(db => db.CustomerPayerAliases.AsNoTracking().SingleAsync(a => a.PayerName == payer));
        Assert.Equal(customer.Id, alias.CustomerId);

        // 覚えた名前は、請求先の一覧の振込名義に出る。
        await WithAsync(sp => sp.GetRequiredService<OpeningBalanceService>().CreateAsync(new OpeningBalanceInput
        {
            CustomerId = customer.Id, ClosingDate = new(2026, 3, 20), CutoverDate = new(2026, 3, 31),
            BillingBalance = 5_000, ReceivedAfterClosing = 0, MonthEndBalance = 5_000,
        }));
        var list = await JsonAsync(await SendAsync(NewClient(), HttpMethod.Get, "/api/billing-customers", token));
        var item = list.EnumerateArray().Single(e => e.GetProperty("id").GetInt32() == customer.Id);
        Assert.Contains(payer, item.GetProperty("aliases").EnumerateArray().Select(a => a.GetString()));
    }

    [Fact]
    public async Task 輸出免税の取引の請求先の確定画面は税区分の初期値が輸出免税になる()
    {
        var token = (await IssueAsync()).Token;
        var admin = await AdminAsync();
        var export = await CustomerAsync(exportTrade: true);
        var domestic = await CustomerAsync();
        var exportId = await DepositAsync(token, await DepositBodyAsync(Guid.NewGuid(), Unique("ｶｲｶﾞｲ"), candidateId: export.Id));
        var domesticId = await DepositAsync(token, await DepositBodyAsync(Guid.NewGuid(), Unique("ｺｸﾅｲ"), candidateId: domestic.Id));

        var exportHtml = await admin.GetStringAsync(new Uri($"/Receipts/Create?unmatchedId={exportId}", UriKind.Relative));
        var domesticHtml = await admin.GetStringAsync(new Uri($"/Receipts/Create?unmatchedId={domesticId}", UriKind.Relative));

        Assert.Contains("data-export-trade=\"true\"", exportHtml, StringComparison.Ordinal);
        Assert.Contains("data-export-trade=\"false\"", domesticHtml, StringComparison.Ordinal);
        // 1行目の税区分の選択肢のうち、選ばれている値。
        static string SelectedTax(string html)
        {
            var select = System.Text.RegularExpressions.Regex.Match(html, "<select[^>]*name=\"Lines\\[0\\]\\.TaxCategory\"[^>]*>(.*?)</select>", System.Text.RegularExpressions.RegexOptions.Singleline).Groups[1].Value;
            return System.Text.RegularExpressions.Regex.Match(select, "<option[^>]*selected[^>]*value=\"(\\d+)\"|<option[^>]*value=\"(\\d+)\"[^>]*selected").Groups.Cast<System.Text.RegularExpressions.Group>().Skip(1).First(g => g.Success).Value;
        }

        Assert.Equal("3", SelectedTax(exportHtml));
        Assert.Equal("1", SelectedTax(domesticHtml));
    }

    [Fact]
    public async Task 覚えるを選ばなければ振込名義は増えない()
    {
        var token = (await IssueAsync()).Token;
        var admin = await AdminAsync();
        var customer = await CustomerAsync();
        var payer = Unique("ｲｹﾀﾞ");
        var id = await DepositAsync(token, await DepositBodyAsync(Guid.NewGuid(), payer));

        var response = await ConfirmAsync(admin, id, customer.Id, remember: false);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(UnmatchedReceiptStatus.Confirmed, (await RowAsync(id)).Status);
        Assert.False(await DbAsync(db => db.CustomerPayerAliases.AnyAsync(a => a.PayerName == payer)));
    }

    [Fact]
    public async Task 別の請求先の振込名義として覚えてある名前は覚えられず入金も作らない()
    {
        var token = (await IssueAsync()).Token;
        var admin = await AdminAsync();
        var owner = await CustomerAsync();
        var other = await CustomerAsync();
        var payer = Unique("ﾏﾂﾓﾄ");
        await DbAsync(async db =>
        {
            db.CustomerPayerAliases.Add(new CustomerPayerAlias { CustomerId = owner.Id, PayerName = payer, NormalizedName = payer.ToUpperInvariant() });
            return await db.SaveChangesAsync();
        });
        var id = await DepositAsync(token, await DepositBodyAsync(Guid.NewGuid(), payer));

        var response = await ConfirmAsync(admin, id, other.Id, remember: true);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(UnmatchedReceiptStatus.Pending, (await RowAsync(id)).Status);
        Assert.False(await DbAsync(db => db.Receipts.AnyAsync(r => r.CustomerId == other.Id)));
        Assert.Equal(owner.Id, (await DbAsync(db => db.CustomerPayerAliases.AsNoTracking().SingleAsync(a => a.PayerName == payer))).CustomerId);
    }

    [Fact]
    public async Task 却下すると状態が変わり理由が残り確定できなくなる()
    {
        var token = (await IssueAsync()).Token;
        var admin = await AdminAsync();
        var customer = await CustomerAsync();
        var id = await DepositAsync(token, await DepositBodyAsync(Guid.NewGuid(), Unique("ｺﾊﾞﾔｼ")));

        var (_, form) = await admin.GetFormAsync("/UnmatchedReceipts");
        var reject = await admin.PostFormAsync("/UnmatchedReceipts/Reject", form, new Dictionary<string, string> { ["id"] = $"{id}", ["note"] = "身に覚えがない入金" });

        Assert.Equal(HttpStatusCode.Redirect, reject.StatusCode);
        var row = await RowAsync(id);
        Assert.Equal(UnmatchedReceiptStatus.Rejected, row.Status);
        Assert.Equal("身に覚えがない入金", row.Note);
        Assert.NotNull(row.ProcessedAt);
        var confirm = await admin.GetAsync($"/Receipts/Create?unmatchedId={id}");
        Assert.Equal(HttpStatusCode.Redirect, confirm.StatusCode);
        Assert.Equal(UnmatchedReceiptStatus.Rejected, (await RowAsync(id)).Status);
        Assert.False(await DbAsync(db => db.Receipts.AnyAsync(r => r.CustomerId == customer.Id)));
    }

    [Fact]
    public async Task 一覧は状態で絞り込める()
    {
        var token = (await IssueAsync()).Token;
        var admin = await AdminAsync();
        var pendingPayer = Unique("ﾆｼﾑﾗ");
        var rejectedPayer = Unique("ﾓﾘﾀ");
        await DepositAsync(token, await DepositBodyAsync(Guid.NewGuid(), pendingPayer));
        var rejectedId = await DepositAsync(token, await DepositBodyAsync(Guid.NewGuid(), rejectedPayer));
        var (_, form) = await admin.GetFormAsync("/UnmatchedReceipts");
        await admin.PostFormAsync("/UnmatchedReceipts/Reject", form, new Dictionary<string, string> { ["id"] = $"{rejectedId}", ["note"] = "テスト" });

        var pending = WebUtility.HtmlDecode(await (await admin.GetAsync("/UnmatchedReceipts")).Content.ReadAsStringAsync());
        var rejected = WebUtility.HtmlDecode(await (await admin.GetAsync("/UnmatchedReceipts?status=rejected")).Content.ReadAsStringAsync());

        Assert.Contains(pendingPayer, pending, StringComparison.Ordinal);
        Assert.DoesNotContain(rejectedPayer, pending, StringComparison.Ordinal);
        Assert.Contains(rejectedPayer, rejected, StringComparison.Ordinal);
        Assert.DoesNotContain(pendingPayer, rejected, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 入金の登録の権限がなければ確定の画面を開けない()
    {
        var token = (await IssueAsync()).Token;
        var id = await DepositAsync(token, await DepositBodyAsync(Guid.NewGuid(), Unique("ﾖｼﾀﾞ")));
        var sales = NewClient();
        await sales.DemoLoginAsync("sales@demo.local");

        var confirm = await sales.GetAsync($"/Receipts/Create?unmatchedId={id}");

        Assert.Equal(HttpStatusCode.Redirect, confirm.StatusCode);
        Assert.StartsWith("/Account/AccessDenied", confirm.Headers.Location?.PathAndQuery, StringComparison.Ordinal);
        Assert.Equal(UnmatchedReceiptStatus.Pending, (await RowAsync(id)).Status);
    }

    [Fact]
    public async Task 確定済みの行を別の請求先で確定し直すことも名義を覚えることもできない()
    {
        var token = (await IssueAsync()).Token;
        var admin = await AdminAsync();
        var first = await CustomerAsync();
        var other = await CustomerAsync();
        var payer = Unique("ﾌｸﾀﾞ");
        var id = await DepositAsync(token, await DepositBodyAsync(Guid.NewGuid(), payer));
        var opened = await OpenConfirmFormAsync(admin, id);
        Assert.Equal(HttpStatusCode.Redirect, (await ConfirmAsync(admin, id, first.Id, remember: false, openedForm: opened)).StatusCode);

        var again = await ConfirmAsync(admin, id, other.Id, remember: true, openedForm: opened);

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Contains("別の請求先", WebUtility.HtmlDecode(await again.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        Assert.False(await DbAsync(db => db.CustomerPayerAliases.AnyAsync(a => a.PayerName == payer)));
        Assert.False(await DbAsync(db => db.Receipts.AnyAsync(r => r.CustomerId == other.Id)));
    }

    [Fact]
    public async Task 同じ確定の送信を2回しても入金は1件で振込名義も1件()
    {
        var token = (await IssueAsync()).Token;
        var admin = await AdminAsync();
        var customer = await CustomerAsync();
        var payer = Unique("ｵｶﾀﾞ");
        var id = await DepositAsync(token, await DepositBodyAsync(Guid.NewGuid(), payer));

        var opened = await OpenConfirmFormAsync(admin, id);
        var first = await ConfirmAsync(admin, id, customer.Id, remember: true, openedForm: opened);
        var second = await ConfirmAsync(admin, id, customer.Id, remember: true, openedForm: opened);

        Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, second.StatusCode);
        Assert.Equal(1, await DbAsync(db => db.Receipts.CountAsync(r => r.CustomerId == customer.Id)));
        Assert.Equal(1, await DbAsync(db => db.CustomerPayerAliases.CountAsync(a => a.PayerName == payer)));
    }

    [Fact]
    public async Task 画面の送信番号を書き換えても入金は預かった送信番号で登録される()
    {
        var token = (await IssueAsync()).Token;
        var admin = await AdminAsync();
        var customer = await CustomerAsync();
        var submission = Guid.NewGuid();
        var id = await DepositAsync(token, await DepositBodyAsync(submission, Unique("ｱﾍﾞ")));

        var response = await ConfirmAsync(admin, id, customer.Id, remember: false, tamperedToken: Guid.NewGuid());

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        // 預かった送信番号で登録されているので、同じ番号の入金の登録は、登録済み（200）になる。
        var body = new Dictionary<string, object?>
        {
            ["submissionToken"] = submission,
            ["customerId"] = customer.Id,
            ["receiptDate"] = "2027-02-10",
            ["lines"] = new[]
            {
                new Dictionary<string, object?>
                {
                    ["lineCategoryId"] = await TransferCategoryIdAsync(),
                    ["amount"] = 12_345,
                    ["bankAccountId"] = await BankAccountIdAsync(),
                },
            },
        };
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(NewClient(), HttpMethod.Post, "/api/receipts", token, body)).StatusCode);
        Assert.Equal(1, await DbAsync(db => db.Receipts.CountAsync(r => r.CustomerId == customer.Id)));
    }

    [Fact]
    public async Task 却下した預かりと同じ送信番号の入金は登録しない()
    {
        var token = (await IssueAsync()).Token;
        var admin = await AdminAsync();
        var customer = await CustomerAsync();
        var submission = Guid.NewGuid();
        var id = await DepositAsync(token, await DepositBodyAsync(submission, Unique("ｵｵﾆｼ")));
        var (_, form) = await admin.GetFormAsync("/UnmatchedReceipts");
        await admin.PostFormAsync("/UnmatchedReceipts/Reject", form, new Dictionary<string, string> { ["id"] = $"{id}", ["note"] = "返金する" });

        var response = await SendAsync(NewClient(), HttpMethod.Post, "/api/receipts", token, new Dictionary<string, object?>
        {
            ["submissionToken"] = submission,
            ["customerId"] = customer.Id,
            ["receiptDate"] = "2027-02-10",
            ["lines"] = new[]
            {
                new Dictionary<string, object?>
                {
                    ["lineCategoryId"] = await TransferCategoryIdAsync(),
                    ["amount"] = 12_345,
                    ["bankAccountId"] = await BankAccountIdAsync(),
                },
            },
        });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.False(await DbAsync(db => db.Receipts.AnyAsync(r => r.CustomerId == customer.Id)));
    }

    [Fact]
    public async Task 入金が登録済みの預かりは却下できず確定だけができる()
    {
        var token = (await IssueAsync()).Token;
        var admin = await AdminAsync();
        var customer = await CustomerAsync();
        var submission = Guid.NewGuid();
        var id = await DepositAsync(token, await DepositBodyAsync(submission, Unique("ｲﾏｲ")));
        // 確定の途中で止まった状態（入金は登録済みで、預かりは未確定）を作る。
        var categoryId = await TransferCategoryIdAsync();
        var accountId = await BankAccountIdAsync();
        await WithAsync(sp => sp.GetRequiredService<ReceiptService>().CreateAsync(new ReceiptInput
        {
            SubmissionToken = submission,
            CustomerId = customer.Id,
            ReceiptDate = new DateOnly(2027, 2, 10),
            Lines = [new ReceiptLineInput { LineCategoryId = categoryId, Amount = 12_345, BankAccountId = accountId }],
        }));

        var (_, form) = await admin.GetFormAsync("/UnmatchedReceipts");
        await admin.PostFormAsync("/UnmatchedReceipts/Reject", form, new Dictionary<string, string> { ["id"] = $"{id}", ["note"] = "却下" });
        Assert.Equal(UnmatchedReceiptStatus.Pending, (await RowAsync(id)).Status);

        var confirm = await ConfirmAsync(admin, id, customer.Id, remember: false);

        Assert.Equal(HttpStatusCode.Redirect, confirm.StatusCode);
        Assert.Equal(UnmatchedReceiptStatus.Confirmed, (await RowAsync(id)).Status);
        Assert.Equal(1, await DbAsync(db => db.Receipts.CountAsync(r => r.CustomerId == customer.Id)));
    }

    [Fact]
    public async Task 正規化した名前が同じ振込名義は別の請求先で覚えられない()
    {
        var token = (await IssueAsync()).Token;
        var admin = await AdminAsync();
        var owner = await CustomerAsync();
        var other = await CustomerAsync();
        var normalized = Unique("ﾔﾏﾀﾞｼｮｳｼﾞ");
        await DbAsync(async db =>
        {
            db.CustomerPayerAliases.Add(new CustomerPayerAlias { CustomerId = owner.Id, PayerName = $"ｶ){normalized}", NormalizedName = normalized });
            return await db.SaveChangesAsync();
        });
        var id = await DepositAsync(token, await DepositBodyAsync(Guid.NewGuid(), $"{normalized}(ｶ", normalized: normalized));

        var response = await ConfirmAsync(admin, id, other.Id, remember: true);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(UnmatchedReceiptStatus.Pending, (await RowAsync(id)).Status);
        Assert.False(await DbAsync(db => db.Receipts.AnyAsync(r => r.CustomerId == other.Id)));
    }

    [Fact]
    public async Task 振込名義は一覧で確かめて削除できる()
    {
        var admin = await AdminAsync();
        var customer = await CustomerAsync();
        var payer = Unique("ｸﾎﾞﾀ");
        var aliasId = await DbAsync(async db =>
        {
            var alias = new CustomerPayerAlias { CustomerId = customer.Id, PayerName = payer, NormalizedName = payer };
            db.CustomerPayerAliases.Add(alias);
            await db.SaveChangesAsync();
            return alias.Id;
        });
        var list = WebUtility.HtmlDecode(await (await admin.GetAsync("/UnmatchedReceipts/Aliases?page=1")).Content.ReadAsStringAsync());

        var (_, form) = await admin.GetFormAsync("/UnmatchedReceipts/Aliases");
        var delete = await admin.PostFormAsync("/UnmatchedReceipts/DeleteAlias", form, new Dictionary<string, string> { ["id"] = $"{aliasId}" });

        Assert.Equal(HttpStatusCode.Redirect, delete.StatusCode);
        Assert.False(await DbAsync(db => db.CustomerPayerAliases.AnyAsync(a => a.Id == aliasId)));
        Assert.NotNull(list);
    }

    [Fact]
    public async Task 預ける内容の検査_小数_日付_正規化名なし_請求先でない候補()
    {
        var token = (await IssueAsync()).Token;
        var parent = await CustomerAsync();
        var child = await CustomerAsync();
        await DbAsync(async db =>
        {
            (await db.Customers.SingleAsync(c => c.Id == child.Id)).BillingCustomerId = parent.Id;
            return await db.SaveChangesAsync();
        });
        var payer = Unique("ｻｲﾄｳ");

        async Task<HttpStatusCode> PostAsync(Action<Dictionary<string, object?>> change)
        {
            var body = await DepositBodyAsync(Guid.NewGuid(), payer);
            change(body);
            return (await SendAsync(NewClient(), HttpMethod.Post, "/api/unmatched-receipts", token, body)).StatusCode;
        }

        Assert.Equal(HttpStatusCode.BadRequest, await PostAsync(b => b["amount"] = 1.5m));
        Assert.Equal(HttpStatusCode.BadRequest, await PostAsync(b => b["receiptDate"] = "1900-01-01"));
        Assert.Equal(HttpStatusCode.BadRequest, await PostAsync(b => b["receiptDate"] = "2999-01-01"));
        Assert.Equal(HttpStatusCode.BadRequest, await PostAsync(b => b["normalizedName"] = string.Empty));
        Assert.Equal(HttpStatusCode.BadRequest, await PostAsync(b => b["source"] = string.Empty));
        Assert.Equal(HttpStatusCode.BadRequest, await PostAsync(b => b["candidateCustomerId"] = child.Id));
        Assert.Equal(HttpStatusCode.BadRequest, await PostAsync(b => b["candidateCustomerId"] = 999_999_999));
        Assert.Equal(HttpStatusCode.BadRequest, await PostAsync(b => b["bankAccountId"] = 999_999_999));
        Assert.Equal(HttpStatusCode.Created, await PostAsync(b => b["candidateCustomerId"] = parent.Id));
    }

    [Fact]
    public async Task 入金が別の請求先で登録済みの預かりは別の請求先で確定できない()
    {
        var token = (await IssueAsync()).Token;
        var admin = await AdminAsync();
        var registered = await CustomerAsync();
        var other = await CustomerAsync();
        var payer = Unique("ﾏｴﾀﾞ");
        var submission = Guid.NewGuid();
        var id = await DepositAsync(token, await DepositBodyAsync(submission, payer));
        var categoryId = await TransferCategoryIdAsync();
        var accountId = await BankAccountIdAsync();
        await WithAsync(sp => sp.GetRequiredService<ReceiptService>().CreateAsync(new ReceiptInput
        {
            SubmissionToken = submission,
            CustomerId = registered.Id,
            ReceiptDate = new DateOnly(2027, 2, 10),
            Lines = [new ReceiptLineInput { LineCategoryId = categoryId, Amount = 12_345, BankAccountId = accountId }],
        }));

        var response = await ConfirmAsync(admin, id, other.Id, remember: true);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(UnmatchedReceiptStatus.Pending, (await RowAsync(id)).Status);
        Assert.False(await DbAsync(db => db.CustomerPayerAliases.AnyAsync(a => a.PayerName == payer)));
        Assert.False(await DbAsync(db => db.Receipts.AnyAsync(r => r.CustomerId == other.Id)));
    }
}
