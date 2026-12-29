using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Integration;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Permissions;
using BusinessCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>
/// 給与・預り金の仕訳の API（登録、二重送信の防止、同じ月の二重計上の防止、取消、納付、権限）の確認。
/// テストクラスごとに DB が別なので、ほかのクラスとは干渉しない。このクラスの中では、対象月（今日から数えた月数）をテストごとに分け、連携名は一意にする。
/// </summary>
public class PayrollJournalsApiTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    /// <summary>今日の日付（アプリの時計）。対象月と日付は、今日からの月数で決める（日付の範囲の検査が、今日の5年後までなので）。</summary>
    private DateOnly Today => Factory.Services.GetRequiredService<TimeProvider>().Today();

    /// <summary>今日の月から数えて n か月後の、月の日付を返す。</summary>
    /// <param name="n">月数（テストごとに分けて、同じ月を使わない）。</param>
    /// <param name="day">日。</param>
    /// <returns>日付。</returns>
    private DateOnly Date(int n, int day) => new DateOnly(Today.Year, Today.Month, 1).AddMonths(n).AddDays(day - 1);

    /// <summary>n か月後の対象月（<c>yyyy-MM</c>）。</summary>
    /// <param name="n">月数。</param>
    /// <returns>対象月。</returns>
    private string M(int n) => Date(n, 1).ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>n か月後の日付（<c>yyyy-MM-dd</c>）。</summary>
    /// <param name="n">月数。</param>
    /// <param name="day">日。</param>
    /// <returns>日付の文字列。</returns>
    private string D(int n, int day) => Date(n, day).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>リダイレクトを追わない、Cookie を持たない新しいクライアントを作る。</summary>
    /// <returns>クライアント。</returns>
    private HttpClient NewClient() => Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    /// <summary>給与仕訳の権限を指定した連携用アカウントのトークンを作る。</summary>
    /// <param name="view">照会を許可するか。</param>
    /// <param name="edit">登録を許可するか。</param>
    /// <param name="cancel">取消を許可するか。</param>
    /// <returns>トークン。</returns>
    private Task<string> TokenAsync(bool view = true, bool edit = true, bool cancel = true)
        => WithAsync(async sp =>
        {
            var input = ApiClientInput.Blank();
            input.Name = $"給与API-{Guid.NewGuid():N}"[..30];
            var row = input.Rows.Single(r => r.Feature == PermissionFeature.PayrollJournals);
            (row.View, row.Edit, row.Cancel) = (view, edit, cancel);
            return (await sp.GetRequiredService<ApiClientService>().CreateAsync(input)).Token;
        });

    /// <summary>給与の送信の本文を作る（標準は、総支給 3,200,000 円、会社負担 510,000 円）。</summary>
    /// <param name="token">送信番号。</param>
    /// <param name="month">対象月（<c>yyyy-MM</c>）。</param>
    /// <param name="date">支給日。</param>
    /// <returns>本文。</returns>
    private static Dictionary<string, object?> PayrollBody(Guid? token, string month, string date) => new()
    {
        ["submissionToken"] = token,
        ["payrollMonth"] = month,
        ["paymentDate"] = date,
        ["gross"] = 3_200_000,
        ["withholdingTax"] = 98_000,
        ["residentTax"] = 150_000,
        ["socialInsuranceEmployee"] = 480_000,
        ["employmentInsuranceEmployee"] = 19_200,
        ["netPay"] = 2_452_800,
        ["socialInsuranceEmployer"] = 480_000,
        ["laborInsuranceEmployer"] = 30_000,
    };

    /// <summary>納付の送信の本文を作る。</summary>
    /// <param name="token">送信番号。</param>
    /// <param name="date">納付日。</param>
    /// <param name="items">明細（種類と金額）。</param>
    /// <returns>本文。</returns>
    private static Dictionary<string, object?> PaymentBody(Guid? token, string date, params (string Kind, int Amount)[] items) => new()
    {
        ["submissionToken"] = token,
        ["paymentDate"] = date,
        ["items"] = items.Select(i => new Dictionary<string, object?> { ["kind"] = i.Kind, ["amount"] = i.Amount }).ToList(),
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

    /// <summary>応答の <c>entryNumbers</c>（作った仕訳の番号）を読む。</summary>
    /// <param name="json">応答の JSON。</param>
    /// <param name="property">項目名。</param>
    /// <returns>仕訳の番号。</returns>
    private static List<string> Numbers(JsonElement json, string property = "entryNumbers")
        => json.GetProperty(property).EnumerateArray().Select(e => e.GetString()!).ToList();

    /// <summary>仕訳の行を、勘定科目コードごとの（借方、貸方）で返す。</summary>
    /// <param name="entryNumber">仕訳番号。</param>
    /// <returns>科目コードごとの借方・貸方。</returns>
    private Task<Dictionary<string, (decimal Debit, decimal Credit)>> LinesAsync(string entryNumber)
        => DbAsync(async db =>
        {
            var lines = await (
                from l in db.JournalEntries.Where(j => j.EntryNumber == entryNumber).SelectMany(j => j.Lines)
                join a in db.Accounts on l.AccountId equals a.Id
                select new { a.Code, l.Debit, l.Credit }).ToListAsync();
            return lines.ToDictionary(l => l.Code, l => (l.Debit, l.Credit));
        });

    /// <summary>科目コードごとの借方・貸方の差し引き（借方−貸方）を、複数の仕訳の合計で返す。</summary>
    /// <param name="entryNumbers">仕訳番号。</param>
    /// <returns>科目コードごとの差し引き。</returns>
    private async Task<Dictionary<string, decimal>> NetAsync(params string[] entryNumbers)
    {
        var net = new Dictionary<string, decimal>();
        foreach (var number in entryNumbers)
        {
            foreach (var (code, (debit, credit)) in await LinesAsync(number))
            {
                net[code] = net.GetValueOrDefault(code) + debit - credit;
            }
        }

        return net;
    }

    /// <summary>給与の種別の仕訳の件数を返す（ほかのテストクラスが同時に作る仕訳を数えないよう、種別で絞る）。</summary>
    /// <returns>件数。</returns>
    private Task<int> PayrollEntryCountAsync() => DbAsync(db => db.JournalEntries.CountAsync(j => j.SourceType == JournalSourceType.Payroll));

    /// <summary>送信番号の記録の件数を返す。</summary>
    /// <param name="token">送信番号。</param>
    /// <returns>件数。</returns>
    private Task<int> PostingCountAsync(Guid token) => DbAsync(db => db.PayrollPostings.CountAsync(p => p.Token == token));

    [Fact]
    public async Task 給与を登録すると支給と会社負担の2つの仕訳が支給日付けで作られる()
    {
        var apiToken = await TokenAsync();
        var submission = Guid.NewGuid();

        var response = await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-journals", apiToken, PayrollBody(submission, M(1), D(1, 25)));

        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString() ?? string.Empty, StringComparison.Ordinal);
        var json = await JsonAsync(response);
        Assert.False(json.GetProperty("alreadyRegistered").GetBoolean());
        Assert.Equal(submission, json.GetProperty("submissionToken").GetGuid());
        var numbers = Numbers(json);
        Assert.Equal(2, numbers.Count);

        var payroll = await LinesAsync(numbers[0]);
        Assert.Equal((3_200_000m, 0m), payroll[SystemAccountCodes.SalaryExpense]);
        Assert.Equal((0m, 98_000m), payroll[SystemAccountCodes.WithholdingTaxPayable]);
        Assert.Equal((0m, 150_000m), payroll[SystemAccountCodes.ResidentTaxPayable]);
        Assert.Equal((0m, 480_000m), payroll[SystemAccountCodes.SocialInsurancePayable]);
        Assert.Equal((0m, 19_200m), payroll[SystemAccountCodes.EmploymentInsurancePayable]);
        Assert.Equal((0m, 2_452_800m), payroll[SystemAccountCodes.OrdinaryDeposit]);
        var employer = await LinesAsync(numbers[1]);
        Assert.Equal((510_000m, 0m), employer[SystemAccountCodes.StatutoryWelfare]);
        Assert.Equal((0m, 480_000m), employer[SystemAccountCodes.SocialInsurancePayable]);
        Assert.Equal((0m, 30_000m), employer[SystemAccountCodes.AccruedLaborInsurance]);

        var entries = await DbAsync(db => db.JournalEntries.Where(j => numbers.Contains(j.EntryNumber)).ToListAsync());
        Assert.All(entries, e =>
        {
            Assert.Equal(JournalSourceType.Payroll, e.SourceType);
            Assert.Equal(Date(1, 25), e.EntryDate);
            Assert.Equal(e.TotalDebit, e.TotalCredit);
        });
        Assert.Contains(entries, e => e.Description == $"給与（{Date(1, 1).Year}年{Date(1, 1).Month}月分）");
        Assert.Contains(entries, e => e.Description == $"給与の会社負担（{Date(1, 1).Year}年{Date(1, 1).Month}月分）");
    }

    [Fact]
    public async Task 会社負担が0円なら会社負担の仕訳は作らない()
    {
        var apiToken = await TokenAsync();
        var body = PayrollBody(Guid.NewGuid(), M(2), D(2, 25));
        body["socialInsuranceEmployer"] = 0;
        body["laborInsuranceEmployer"] = 0;

        var response = await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-journals", apiToken, body);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Single(Numbers(await JsonAsync(response)));
    }

    [Fact]
    public async Task 同じ送信番号で同じ内容の2回目は200で仕訳も記録も増えない()
    {
        var apiToken = await TokenAsync();
        var submission = Guid.NewGuid();
        var first = await JsonAsync(await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-journals", apiToken, PayrollBody(submission, M(3), D(3, 25))));
        var entriesBefore = await PayrollEntryCountAsync();

        var second = await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-journals", apiToken, PayrollBody(submission, M(3), D(3, 25)));

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var json = await JsonAsync(second);
        Assert.True(json.GetProperty("alreadyRegistered").GetBoolean());
        Assert.Equal(Numbers(first), Numbers(json));
        Assert.Equal(entriesBefore, await PayrollEntryCountAsync());
        Assert.Equal(1, await PostingCountAsync(submission));
    }

    [Fact]
    public async Task 同じ送信番号で内容が違えば409で別の送信番号で同じ月も409()
    {
        var apiToken = await TokenAsync();
        var submission = Guid.NewGuid();
        await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-journals", apiToken, PayrollBody(submission, M(4), D(4, 25)));
        var entriesBefore = await PayrollEntryCountAsync();

        // 同じ送信番号で、1円違う内容。
        var changed = PayrollBody(submission, M(4), D(4, 25));
        changed["laborInsuranceEmployer"] = 30_001;
        var sameTokenDifferent = await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-journals", apiToken, changed);
        // 別の送信番号で、同じ月。
        var otherTokenSameMonth = await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-journals", apiToken, PayrollBody(Guid.NewGuid(), M(4), D(4, 25)));
        // 納付の API に、給与で使った送信番号を送っても、内容が違うので 409。
        var asPayment = await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-payments", apiToken, PaymentBody(submission, D(5, 10), ("WithholdingTax", 98_000)));

        Assert.Equal(HttpStatusCode.Conflict, sameTokenDifferent.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, otherTokenSameMonth.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, asPayment.StatusCode);
        Assert.Equal(entriesBefore, await PayrollEntryCountAsync());
    }

    [Fact]
    public async Task 入力の誤りは400で仕訳も記録も増えない()
    {
        var apiToken = await TokenAsync();
        var entriesBefore = await PayrollEntryCountAsync();
        var postingsBefore = await DbAsync(db => db.PayrollPostings.CountAsync());
        var cases = new List<(string Name, Dictionary<string, object?> Body)>();

        void Add(string name, Action<Dictionary<string, object?>> change)
        {
            var body = PayrollBody(Guid.NewGuid(), M(5), D(5, 25));
            change(body);
            cases.Add((name, body));
        }

        Add("送信番号なし", b => b["submissionToken"] = null);
        Add("空の送信番号", b => b["submissionToken"] = Guid.Empty);
        Add("貸借が1円ずれる", b => b["netPay"] = 2_452_801);
        Add("マイナスの金額", b => (b["socialInsuranceEmployer"], b["laborInsuranceEmployer"]) = (-1, 31_000));
        Add("小数の金額", b => (b["gross"], b["netPay"]) = (3_200_000.5m, 2_452_800.5m));
        Add("総支給額が0", b => (b["gross"], b["withholdingTax"], b["residentTax"], b["socialInsuranceEmployee"], b["employmentInsuranceEmployee"], b["netPay"]) = (0, 0, 0, 0, 0, 0));
        Add("項目の欠け", b => b.Remove("residentTax"));
        Add("月の形が違う", b => b["payrollMonth"] = "2080/05");
        Add("存在しない月", b => b["payrollMonth"] = "2080-13");
        Add("月がない", b => b["payrollMonth"] = null);
        Add("支給日が月より前", b => b["paymentDate"] = Date(5, 1).AddDays(-1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        Add("支給日がない", b => b["paymentDate"] = null);

        foreach (var (name, body) in cases)
        {
            var response = await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-journals", apiToken, body);
            Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{name}: {response.StatusCode}");
        }

        Assert.Equal(entriesBefore, await PayrollEntryCountAsync());
        Assert.Equal(postingsBefore, await DbAsync(db => db.PayrollPostings.CountAsync()));
    }

    [Fact]
    public async Task 取り消すと赤仕訳で元に戻り2回目の取消は200で取り消し済みの送信番号は再利用できない()
    {
        var apiToken = await TokenAsync();
        var submission = Guid.NewGuid();
        var registered = Numbers(await JsonAsync(await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-journals", apiToken, PayrollBody(submission, M(6), D(6, 25)))));

        var cancel = await SendAsync(NewClient(), HttpMethod.Delete, $"/api/payroll-journals/{submission}", apiToken);

        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        var json = await JsonAsync(cancel);
        Assert.False(json.GetProperty("alreadyCancelled").GetBoolean());
        var cancelNumbers = Numbers(json, "cancelEntryNumbers");
        Assert.Equal(2, cancelNumbers.Count);
        // 元の仕訳と赤仕訳を足すと、どの科目も 0 円に戻る。
        Assert.All(await NetAsync([.. registered, .. cancelNumbers]), kv => Assert.Equal(0m, kv.Value));
        var reds = await DbAsync(db => db.JournalEntries.Where(j => cancelNumbers.Contains(j.EntryNumber)).ToListAsync());
        Assert.All(reds, r =>
        {
            Assert.Equal(JournalSourceType.Payroll, r.SourceType);
            Assert.Equal(Date(6, 25), r.EntryDate);
        });

        var again = await SendAsync(NewClient(), HttpMethod.Delete, $"/api/payroll-journals/{submission}", apiToken);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        var againJson = await JsonAsync(again);
        Assert.True(againJson.GetProperty("alreadyCancelled").GetBoolean());
        Assert.Equal(cancelNumbers, Numbers(againJson, "cancelEntryNumbers"));
        Assert.Equal(registered.Count + cancelNumbers.Count, await DbAsync(db => db.JournalEntries.CountAsync(j => (registered.Concat(cancelNumbers)).Contains(j.EntryNumber))));

        // 取り消した送信番号の再送は、登録されていると誤解させないよう 409。
        var resend = await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-journals", apiToken, PayrollBody(submission, M(6), D(6, 25)));
        Assert.Equal(HttpStatusCode.Conflict, resend.StatusCode);
    }

    [Fact]
    public async Task 取り消したあとは新しい送信番号で同じ月を送り直せる()
    {
        var apiToken = await TokenAsync();
        var first = Guid.NewGuid();
        await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-journals", apiToken, PayrollBody(first, M(7), D(7, 25)));
        await SendAsync(NewClient(), HttpMethod.Delete, $"/api/payroll-journals/{first}", apiToken);

        var retry = await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-journals", apiToken, PayrollBody(Guid.NewGuid(), M(7), D(7, 27)));

        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
    }

    [Fact]
    public async Task 取消の日付を指定できる()
    {
        var apiToken = await TokenAsync();
        var submission = Guid.NewGuid();
        await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-journals", apiToken, PayrollBody(submission, M(8), D(8, 25)));

        var cancel = await SendAsync(NewClient(), HttpMethod.Delete, $"/api/payroll-journals/{submission}?date={D(9, 2)}", apiToken);

        var numbers = Numbers(await JsonAsync(cancel), "cancelEntryNumbers");
        var dates = await DbAsync(db => db.JournalEntries.Where(j => numbers.Contains(j.EntryNumber)).Select(j => j.EntryDate).ToListAsync());
        Assert.Equal([Date(9, 2), Date(9, 2)], dates);
    }

    [Fact]
    public async Task 登録の状態を照会でき存在しない送信番号の照会と取消は404()
    {
        var apiToken = await TokenAsync();
        var submission = Guid.NewGuid();
        var registered = Numbers(await JsonAsync(await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-journals", apiToken, PayrollBody(submission, M(9), D(9, 25)))));

        var status = await JsonAsync(await SendAsync(NewClient(), HttpMethod.Get, $"/api/payroll-journals/{submission}", apiToken));

        Assert.Equal("Payroll", status.GetProperty("kind").GetString());
        Assert.Equal(M(9), status.GetProperty("payrollMonth").GetString());
        Assert.Equal(D(9, 25), status.GetProperty("postingDate").GetString());
        Assert.False(status.GetProperty("isCancelled").GetBoolean());
        Assert.Equal(registered, Numbers(status));
        Assert.Empty(Numbers(status, "cancelEntryNumbers"));

        await SendAsync(NewClient(), HttpMethod.Delete, $"/api/payroll-journals/{submission}", apiToken);
        var cancelled = await JsonAsync(await SendAsync(NewClient(), HttpMethod.Get, $"/api/payroll-journals/{submission}", apiToken));
        Assert.True(cancelled.GetProperty("isCancelled").GetBoolean());
        Assert.Equal(2, Numbers(cancelled, "cancelEntryNumbers").Count);

        var unknown = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(NewClient(), HttpMethod.Get, $"/api/payroll-journals/{unknown}", apiToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(NewClient(), HttpMethod.Delete, $"/api/payroll-journals/{unknown}", apiToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(NewClient(), HttpMethod.Delete, $"/api/payroll-payments/{unknown}", apiToken)).StatusCode);
    }

    [Fact]
    public async Task 預り金の納付は預り金を借方に普通預金を貸方にして二重送信と取消に対応する()
    {
        var apiToken = await TokenAsync();
        var submission = Guid.NewGuid();
        var body = PaymentBody(submission, D(10, 10), ("SocialInsurance", 960_000), ("WithholdingTax", 98_000));

        var response = await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-payments", apiToken, body);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var numbers = Numbers(await JsonAsync(response));
        var number = Assert.Single(numbers);
        var lines = await LinesAsync(number);
        Assert.Equal((98_000m, 0m), lines[SystemAccountCodes.WithholdingTaxPayable]);
        Assert.Equal((960_000m, 0m), lines[SystemAccountCodes.SocialInsurancePayable]);
        Assert.Equal((0m, 1_058_000m), lines[SystemAccountCodes.OrdinaryDeposit]);
        Assert.Equal(JournalSourceType.Payroll, await DbAsync(db => db.JournalEntries.Where(j => j.EntryNumber == number).Select(j => j.SourceType).SingleAsync()));

        // 明細の並びを変えても、同じ内容なので 200。
        var reordered = PaymentBody(submission, D(10, 10), ("WithholdingTax", 98_000), ("SocialInsurance", 960_000));
        var again = await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-payments", apiToken, reordered);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(1, await PostingCountAsync(submission));

        // 金額が違えば 409。給与の取消の URL では、納付の送信番号は見つからない（404）。
        var changed = await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-payments", apiToken, PaymentBody(submission, D(10, 10), ("WithholdingTax", 98_001)));
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(NewClient(), HttpMethod.Delete, $"/api/payroll-journals/{submission}", apiToken)).StatusCode);

        var cancel = await SendAsync(NewClient(), HttpMethod.Delete, $"/api/payroll-payments/{submission}", apiToken);
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        Assert.All(await NetAsync([.. numbers, .. Numbers(await JsonAsync(cancel), "cancelEntryNumbers")]), kv => Assert.Equal(0m, kv.Value));
    }

    [Fact]
    public async Task 納付の入力の誤りは400()
    {
        var apiToken = await TokenAsync();
        var entriesBefore = await PayrollEntryCountAsync();
        var bodies = new Dictionary<string, Dictionary<string, object?>>
        {
            ["明細なし"] = PaymentBody(Guid.NewGuid(), D(10, 10)),
            ["種類の重複"] = PaymentBody(Guid.NewGuid(), D(10, 10), ("ResidentTax", 1), ("ResidentTax", 2)),
            ["金額0"] = PaymentBody(Guid.NewGuid(), D(10, 10), ("ResidentTax", 0)),
            ["マイナス"] = PaymentBody(Guid.NewGuid(), D(10, 10), ("ResidentTax", -5)),
            ["未知の種類"] = PaymentBody(Guid.NewGuid(), D(10, 10), ("Bonus", 100)),
            ["送信番号なし"] = PaymentBody(null, D(10, 10), ("ResidentTax", 1)),
            ["納付日なし"] = PaymentBody(Guid.NewGuid(), null!, ("ResidentTax", 1)),
        };

        foreach (var (name, body) in bodies)
        {
            var response = await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-payments", apiToken, body);
            Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{name}: {response.StatusCode}");
        }

        Assert.Equal(entriesBefore, await PayrollEntryCountAsync());
    }

    [Fact]
    public async Task トークンがなければ401で画面のCookieでは入れず権限がなければ403()
    {
        var body = PayrollBody(Guid.NewGuid(), M(11), D(11, 25));
        var admin = NewClient();
        await admin.DemoLoginAsync("admin@demo.local");
        var (_, antiforgery) = await admin.GetFormAsync("/");

        var anonymous = await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-journals", null, body);
        using var cookieRequest = new HttpRequestMessage(HttpMethod.Post, "/api/payroll-journals") { Content = JsonContent.Create(body, options: JsonSerializerOptions.Web) };
        cookieRequest.Headers.Add("RequestVerificationToken", antiforgery);
        var cookieOnly = await admin.SendAsync(cookieRequest);
        var noEdit = await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-journals", await TokenAsync(edit: false, cancel: false), body);
        var noEditPayment = await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-payments", await TokenAsync(edit: false, cancel: false), PaymentBody(Guid.NewGuid(), D(11, 10), ("ResidentTax", 1)));
        var none = await SendAsync(NewClient(), HttpMethod.Get, $"/api/payroll-journals/{Guid.NewGuid()}", await TokenAsync(view: false, edit: false, cancel: false));

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, cookieOnly.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, noEdit.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, noEditPayment.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, none.StatusCode);
        Assert.Equal(0, await DbAsync(db => db.PayrollPostings.CountAsync(p => p.PayrollMonth == Date(11, 1))));
    }

    [Fact]
    public async Task 登録の権限だけでは取消せず取消の権限だけでは登録できない()
    {
        var submission = Guid.NewGuid();
        var editOnly = await TokenAsync(view: false, edit: true, cancel: false);
        await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-journals", editOnly, PayrollBody(submission, M(12), D(12, 25)));

        var denyCancel = await SendAsync(NewClient(), HttpMethod.Delete, $"/api/payroll-journals/{submission}", editOnly);
        var cancelOnly = await TokenAsync(view: false, edit: false, cancel: true);
        var denyRegister = await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-journals", cancelOnly, PayrollBody(Guid.NewGuid(), M(13), D(13, 25)));
        var viewAllowed = await SendAsync(NewClient(), HttpMethod.Get, $"/api/payroll-journals/{submission}", editOnly);

        Assert.Equal(HttpStatusCode.Forbidden, denyCancel.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, denyRegister.StatusCode);
        // 登録の権限があれば、照会も使える（権限の設定は、登録か取消を許可すると、照会も許可になる）。
        Assert.Equal(HttpStatusCode.OK, viewAllowed.StatusCode);
        Assert.False(await DbAsync(db => db.PayrollPostings.AnyAsync(p => p.Token == submission && p.Status == PayrollPostingStatus.Cancelled)));
    }

    [Fact]
    public async Task 同じ送信番号を同時に送っても登録は1件だけで残りは200()
    {
        var apiToken = await TokenAsync();
        var submission = Guid.NewGuid();
        var entriesBefore = await PayrollEntryCountAsync();

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-journals", apiToken, PayrollBody(submission, M(14), D(14, 25)))));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(7, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(1, await PostingCountAsync(submission));
        // 仕訳は、登録できた1件分（2つ）だけ。同時に落ちた分の欠番は許す。
        Assert.Equal(entriesBefore + 2, await PayrollEntryCountAsync());
    }

    [Fact]
    public async Task 別の送信番号で同じ月を同時に送っても登録は1件だけ()
    {
        var apiToken = await TokenAsync();
        var tokens = Enumerable.Range(0, 6).Select(_ => Guid.NewGuid()).ToList();

        var responses = await Task.WhenAll(tokens.Select(t =>
            SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-journals", apiToken, PayrollBody(t, M(15), D(15, 25)))));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(5, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        Assert.Equal(1, await DbAsync(db => db.PayrollPostings.CountAsync(p => p.PayrollMonth == Date(15, 1))));
    }

    [Fact]
    public async Task 登録済みの送信番号に不正な金額を送っても200にせず400になる()
    {
        var apiToken = await TokenAsync();
        var submission = Guid.NewGuid();
        await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-journals", apiToken, PayrollBody(submission, M(18), D(18, 25)));

        // 小数は丸めると登録済みと同じ内容になるが、不正な入力なので 400。
        var fractional = PayrollBody(submission, M(18), D(18, 25));
        fractional["withholdingTax"] = 98_000.4m;
        var negative = PayrollBody(submission, M(18), D(18, 25));
        negative["residentTax"] = -150_000;

        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-journals", apiToken, fractional)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-journals", apiToken, negative)).StatusCode);
    }

    [Fact]
    public async Task 日付は範囲の外を断り取消の日付は元の仕訳の日付以降に限る()
    {
        var apiToken = await TokenAsync();
        var submission = Guid.NewGuid();
        var tooLate = Today.AddYears(5).AddDays(1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var tooLateMonth = Today.AddYears(5).AddMonths(1).ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);

        var before2000 = await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-journals", apiToken, PayrollBody(Guid.NewGuid(), "1999-12", "1999-12-25"));
        var farFuture = await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-journals", apiToken, PayrollBody(Guid.NewGuid(), tooLateMonth, tooLate));
        var paymentOld = await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-payments", apiToken, PaymentBody(Guid.NewGuid(), "0001-01-01", ("ResidentTax", 1)));
        var paymentFar = await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-payments", apiToken, PaymentBody(Guid.NewGuid(), "9999-12-31", ("ResidentTax", 1)));
        Assert.Equal(HttpStatusCode.BadRequest, before2000.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, farFuture.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, paymentOld.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, paymentFar.StatusCode);

        await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-journals", apiToken, PayrollBody(submission, M(19), D(19, 25)));
        var earlier = await SendAsync(NewClient(), HttpMethod.Delete, $"/api/payroll-journals/{submission}?date={D(19, 24)}", apiToken);
        var empty = await SendAsync(NewClient(), HttpMethod.Delete, $"/api/payroll-journals/{submission}?date=", apiToken);
        var garbage = await SendAsync(NewClient(), HttpMethod.Delete, $"/api/payroll-journals/{submission}?date=abc", apiToken);
        var sameDay = await SendAsync(NewClient(), HttpMethod.Delete, $"/api/payroll-journals/{submission}?date={D(19, 25)}", apiToken);

        Assert.Equal(HttpStatusCode.BadRequest, earlier.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, garbage.StatusCode);
        // 断られた取消は、何も取り消していない。元の日付と同じ日付なら、取り消せる。
        Assert.Equal(HttpStatusCode.OK, sameDay.StatusCode);
        Assert.False((await JsonAsync(sameDay)).GetProperty("alreadyCancelled").GetBoolean());
    }

    [Fact]
    public async Task 納付の種類は名前だけを受け付け数字やコンマ区切りは断る()
    {
        var apiToken = await TokenAsync();
        var entriesBefore = await PayrollEntryCountAsync();

        async Task<HttpStatusCode> PostAsync(object kind)
        {
            var body = new Dictionary<string, object?>
            {
                ["submissionToken"] = Guid.NewGuid(),
                ["paymentDate"] = D(1, 10),
                ["items"] = new[] { new Dictionary<string, object?> { ["kind"] = kind, ["amount"] = 100 } },
            };
            return (await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-payments", apiToken, body)).StatusCode;
        }

        Assert.Equal(HttpStatusCode.BadRequest, await PostAsync(1));
        Assert.Equal(HttpStatusCode.BadRequest, await PostAsync("WithholdingTax, ResidentTax"));
        Assert.Equal(HttpStatusCode.BadRequest, await PostAsync("3"));
        Assert.Equal(HttpStatusCode.BadRequest, await PostAsync("Bonus"));
        Assert.Equal(entriesBefore, await PayrollEntryCountAsync());
        // 名前は大文字小文字を区別しない。
        Assert.Equal(HttpStatusCode.Created, await PostAsync("withholdingtax"));
    }

    [Fact]
    public async Task JSONの形の誤りは400でどれも500にならない()
    {
        var apiToken = await TokenAsync();
        var postings = await DbAsync(db => db.PayrollPostings.CountAsync());
        var bodies = new[]
        {
            """{"submissionToken":"not-a-guid","payrollMonth":"2080-01"}""",
            """{"submissionToken":"%T%","payrollMonth":"x","paymentDate":"never","gross":1}""",
            """{"submissionToken":"%T%","payrollMonth":"2080-01","paymentDate":"2080-01-25","gross":"abc"}""",
            """{"submissionToken":"%T%","payrollMonth":5}""",
            "[]",
            "null",
            "{",
        };
        foreach (var raw in bodies)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/payroll-journals")
            {
                Content = new StringContent(raw.Replace("%T%", Guid.NewGuid().ToString(), StringComparison.Ordinal), System.Text.Encoding.UTF8, "application/json"),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiToken);
            var response = await NewClient().SendAsync(request);
            Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{raw}: {response.StatusCode}");
        }

        var payments = new[]
        {
            """{"submissionToken":"%T%","paymentDate":"2080-01-10","items":null}""",
            """{"submissionToken":"%T%","paymentDate":"2080-01-10","items":[null]}""",
            """{"submissionToken":"%T%","paymentDate":"2080-01-10","items":[{"kind":"ResidentTax"}]}""",
            """{"submissionToken":"%T%","paymentDate":"2080-01-10","items":[{"kind":"ResidentTax","amount":"x"}]}""",
            """{"submissionToken":"%T%","paymentDate":"2080-01-10","items":"abc"}""",
        };
        foreach (var raw in payments)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/payroll-payments")
            {
                Content = new StringContent(raw.Replace("%T%", Guid.NewGuid().ToString(), StringComparison.Ordinal), System.Text.Encoding.UTF8, "application/json"),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiToken);
            var response = await NewClient().SendAsync(request);
            Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{raw}: {response.StatusCode}");
        }

        Assert.Equal(postings, await DbAsync(db => db.PayrollPostings.CountAsync()));
    }

    [Fact]
    public async Task 画面のCookieだけでは取消も照会も納付の登録もできず401()
    {
        var submission = Guid.NewGuid();
        await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-journals", await TokenAsync(), PayrollBody(submission, M(20), D(20, 25)));
        var admin = NewClient();
        await admin.DemoLoginAsync("admin@demo.local");
        var (_, antiforgery) = await admin.GetFormAsync("/");

        async Task<HttpStatusCode> ViaCookieAsync(HttpMethod method, string url, object? body = null)
        {
            using var request = new HttpRequestMessage(method, url);
            request.Headers.Add("RequestVerificationToken", antiforgery);
            if (body is not null)
            {
                request.Content = JsonContent.Create(body, options: JsonSerializerOptions.Web);
            }

            return (await admin.SendAsync(request)).StatusCode;
        }

        Assert.Equal(HttpStatusCode.Unauthorized, await ViaCookieAsync(HttpMethod.Delete, $"/api/payroll-journals/{submission}"));
        Assert.Equal(HttpStatusCode.Unauthorized, await ViaCookieAsync(HttpMethod.Delete, $"/api/payroll-payments/{submission}"));
        Assert.Equal(HttpStatusCode.Unauthorized, await ViaCookieAsync(HttpMethod.Get, $"/api/payroll-journals/{submission}"));
        Assert.Equal(HttpStatusCode.Unauthorized, await ViaCookieAsync(HttpMethod.Get, $"/api/payroll-payments/{submission}"));
        Assert.Equal(HttpStatusCode.Unauthorized, await ViaCookieAsync(HttpMethod.Post, "/api/payroll-payments", PaymentBody(Guid.NewGuid(), D(20, 10), ("ResidentTax", 1))));
        Assert.False(await DbAsync(db => db.PayrollPostings.AnyAsync(p => p.Token == submission && p.Status == PayrollPostingStatus.Cancelled)));
    }

    [Fact]
    public async Task 同じ送信番号の取消を同時に送っても赤仕訳は1組だけで全部200()
    {
        var apiToken = await TokenAsync();
        var submission = Guid.NewGuid();
        var registered = Numbers(await JsonAsync(await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-journals", apiToken, PayrollBody(submission, M(21), D(21, 25)))));

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ =>
            SendAsync(NewClient(), HttpMethod.Delete, $"/api/payroll-journals/{submission}", apiToken)));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        var json = await Task.WhenAll(responses.Select(JsonAsync));
        Assert.Equal(1, json.Count(j => !j.GetProperty("alreadyCancelled").GetBoolean()));
        Assert.All(json, j => Assert.Equal(2, Numbers(j, "cancelEntryNumbers").Count));
        // 赤仕訳は、元の仕訳と合わせて4つ（2組）だけ。
        Assert.Equal(1, await DbAsync(db => db.PayrollPostings.CountAsync(p => p.Token == submission && p.Status == PayrollPostingStatus.Cancelled)));
        var cancelNumbers = Numbers(json[0], "cancelEntryNumbers");
        Assert.All(await NetAsync([.. registered, .. cancelNumbers]), kv => Assert.Equal(0m, kv.Value));
    }

    [Fact]
    public async Task 残高の再計算中で保存できないときは400でなく再試行できる503で何も残らず再計算が終われば同じ送信が通る()
    {
        var apiToken = await TokenAsync();
        var submission = Guid.NewGuid();
        MonthlyBalanceLock.SharedTimeoutMilliseconds = 300;
        try
        {
            await using var connection = new SqlConnection(Factory.ConnectionString);
            await connection.OpenAsync();
            await using var rebuilding = await connection.BeginTransactionAsync();
            await using (var command = connection.CreateCommand())
            {
                command.Transaction = (SqlTransaction)rebuilding;
                command.CommandText = "DECLARE @r int; EXEC @r = sp_getapplock 'MonthlyBalances', 'Exclusive', 'Transaction', 0; IF @r < 0 THROW 50000, 'lock failed', 1;";
                await command.ExecuteNonQueryAsync();
            }

            var busy = await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-journals", apiToken, PayrollBody(submission, M(22), D(22, 25)));

            Assert.Equal(HttpStatusCode.ServiceUnavailable, busy.StatusCode);
            Assert.Equal("30", busy.Headers.RetryAfter?.Delta?.TotalSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Assert.Equal(0, await PostingCountAsync(submission));
            await rebuilding.RollbackAsync();
        }
        finally
        {
            MonthlyBalanceLock.ResetTimeouts();
        }

        var retry = await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-journals", apiToken, PayrollBody(submission, M(22), D(22, 25)));
        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
    }

    /// <summary>仕訳番号の末尾の連番を返す（番号は、接頭辞と 0 埋めの連番）。</summary>
    /// <param name="number">仕訳番号。</param>
    /// <returns>連番。</returns>
    private static long Sequence(string number) => long.Parse(new string(number.Reverse().TakeWhile(char.IsDigit).Reverse().ToArray()), System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public async Task 断られた送信は仕訳番号を使わず次の登録の番号は続きになる()
    {
        var apiToken = await TokenAsync();
        var first = Numbers(await JsonAsync(await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-journals", apiToken, PayrollBody(Guid.NewGuid(), M(23), D(23, 25)))));

        // 同じ月を別の送信番号で送る（409）、不正な金額を送る（400）、内容違いの再送（409）。どれも番号を使わない。
        Assert.Equal(HttpStatusCode.Conflict, (await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-journals", apiToken, PayrollBody(Guid.NewGuid(), M(23), D(23, 25)))).StatusCode);
        var invalid = PayrollBody(Guid.NewGuid(), M(24), D(24, 25));
        invalid["netPay"] = 1;
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-journals", apiToken, invalid)).StatusCode);

        var next = Numbers(await JsonAsync(await SendAsync(NewClient(), HttpMethod.Post, "/api/payroll-journals", apiToken, PayrollBody(Guid.NewGuid(), M(24), D(24, 25)))));

        Assert.Equal(Sequence(first[^1]) + 1, Sequence(next[0]));
    }
}

