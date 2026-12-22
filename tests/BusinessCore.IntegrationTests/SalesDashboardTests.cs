using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BusinessCore.Application.Reports;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Infrastructure.Persistence;
using BusinessCore.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>
/// 売上ダッシュボード（サービスと JSON API と画面）の確認。月の確認は2031年（前年同期は2030年）、上位の確認は2032年、商品別は2033年と、テストごとに期間を分けて作る（同じ DB を使うので、売上が混ざらないように）。
/// 数字は手で計算できるように、商品の単価と数量で決める（数量1、税抜）。
/// </summary>
public class SalesDashboardTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private static readonly DateOnly From = new(2031, 1, 1);
    private static readonly DateOnly To = new(2031, 3, 31);

    private HttpClient NewClient() => Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    /// <summary>何の権限もないユーザーでログインしたクライアント（ユーザーがなければ作る）。</summary>
    private async Task<HttpClient> NoPermissionClientAsync()
    {
        const string email = "dashboard-nobody@test.local";
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            if (await users.FindByEmailAsync(email) is null)
            {
                var result = await users.CreateAsync(
                    new AppUser { UserName = email, Email = email, EmailConfirmed = true, DisplayName = "権限なし" }, "Pass!word123");
                Assert.True(result.Succeeded);
            }
        }

        var client = NewClient();
        var (_, token) = await client.GetFormAsync("/Account/Login");
        var login = await client.PostFormAsync("/Account/Login", token, new Dictionary<string, string> { ["Email"] = email, ["Password"] = "Pass!word123" });
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        return client;
    }

    private async Task<int> CustomerAsync(string code)
    {
        var customer = new Customer { Code = code, Name = $"ダッシュボードの会社{code}", ClosingDayValues = [10, 20] };
        await DbAsync(async db =>
        {
            db.Add(customer);
            return await db.SaveChangesAsync();
        });
        return customer.Id;
    }

    /// <summary>1明細だけの直接売上を登録する（区分の扱いを指定して、返品などもできる）。</summary>
    private async Task SaleAsync(int customerId, DateOnly date, decimal price, LineBehavior behavior = LineBehavior.Normal, string productCode = "P-2003")
    {
        var productId = await DbAsync(db => db.Products.Where(p => p.Code == productCode).Select(p => p.Id).SingleAsync());
        var categoryId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == behavior).Select(c => c.Id).FirstAsync());
        await WithAsync(sp => sp.GetRequiredService<DirectSaleService>().CreateDirectAsync(new DirectSaleInput
        {
            CustomerId = customerId,
            SalesDate = date,
            Lines = [new() { LineCategoryId = categoryId, ProductId = productId, Quantity = 1, UnitPrice = price }],
        }));
    }

    private Task<SalesDashboardModel> BuildAsync(DateOnly from, DateOnly to)
        => WithAsync(sp => sp.GetRequiredService<SalesDashboardService>().BuildAsync(from, to));

    [Fact]
    public async Task 月ごとの売上と前年同月を並べ売上のない月は0で入れる()
    {
        var customer = await CustomerAsync("T-DB01");
        await SaleAsync(customer, new(2031, 1, 10), 1_000);
        await SaleAsync(customer, new(2031, 3, 5), 500);
        await SaleAsync(customer, new(2030, 1, 12), 800);

        var model = await BuildAsync(From, To);

        Assert.Equal(["2031-01", "2031-02", "2031-03"], model.Months.Select(m => m.Month));
        Assert.Equal([1_000m, 0m, 500m], model.Months.Select(m => m.Amount));
        Assert.Equal([800m, 0m, 0m], model.Months.Select(m => m.PreviousAmount));
        Assert.Equal([1, 0, 1], model.Months.Select(m => m.Count));
        Assert.Equal(1_500m, model.Total.Amount);
        Assert.Equal(800m, model.Total.PreviousAmount);
        Assert.Equal(187.5m, model.Total.Percent);
        Assert.Equal([125.0m, null, null], model.Months.Select(m => m.Percent));
        Assert.Equal(2, model.Total.Count);
    }

    [Fact]
    public async Task 得意先別は売上の大きい順に上位10件で構成比はプラスの合計に対する割合()
    {
        // 売上 100〜1,100 の11社（プラスの合計 6,600）と、返品だけの1社（-50）。
        for (var i = 1; i <= 11; i++)
        {
            await SaleAsync(await CustomerAsync($"T-DB{i + 10:00}"), new(2032, 2, 1), i * 100);
        }

        await SaleAsync(await CustomerAsync("T-DB99"), new(2032, 2, 2), 50, LineBehavior.Return);

        var model = await BuildAsync(new(2032, 1, 1), new(2032, 3, 31));

        Assert.Equal(10, model.TopCustomers.Count);
        Assert.Equal([1_100m, 1_000m, 900m, 800m, 700m, 600m, 500m, 400m, 300m, 200m], model.TopCustomers.Select(r => r.Amount));
        Assert.Equal(1_100m / 6_600m, model.TopCustomers[0].Share);
        Assert.StartsWith("T-DB21 ", model.TopCustomers[0].Label, StringComparison.Ordinal);
        Assert.DoesNotContain(model.TopCustomers, r => r.Amount <= 0);
        // 全体の売上は、返品を引いた 6,550。
        Assert.Equal(6_550m, model.Total.Amount);
    }

    [Fact]
    public async Task 商品別の上位も同じ形で出る()
    {
        var customer = await CustomerAsync("T-DB30");
        await SaleAsync(customer, new(2033, 3, 1), 700, productCode: "P-2003");

        var model = await BuildAsync(new(2033, 3, 1), new(2033, 3, 31));

        var top = Assert.Single(model.TopProducts);
        Assert.Equal(700m, top.Amount);
        Assert.Equal(1m, top.Share);
        Assert.StartsWith("P-2003 ", top.Label, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 売上がない期間でも落ちずに0の月を返す()
    {
        var model = await BuildAsync(new(2040, 1, 1), new(2040, 2, 28));

        Assert.Equal(2, model.Months.Count);
        Assert.All(model.Months, m => Assert.Equal(0m, m.Amount));
        Assert.Empty(model.TopCustomers);
        Assert.Equal(0m, model.Total.Amount);
        Assert.Null(model.Total.Percent);
    }

    [Fact]
    public async Task 前年比は売上集計と同じ丸めで小数第1位までの割合にする()
    {
        // 2036-01 は 1,001 / 2,000 = 50.05% → 売上集計と同じく 50.1%（切り上げ）。
        var customer = await CustomerAsync("T-DB41");
        await SaleAsync(customer, new(2036, 1, 5), 1_001);
        await SaleAsync(customer, new(2035, 1, 5), 2_000);

        var model = await BuildAsync(new(2036, 1, 1), new(2036, 1, 31));

        Assert.Equal(50.1m, model.Total.Percent);
        Assert.Equal(50.1m, model.Months.Single().Percent);
    }

    [Fact]
    public async Task 月ごとの合計は全体と一致し売上集計の月別とも同じ数字になる()
    {
        var customer = await CustomerAsync("T-DB42");
        await SaleAsync(customer, new(2037, 1, 5), 1_000);
        await SaleAsync(customer, new(2037, 2, 5), 300);
        await SaleAsync(customer, new(2037, 2, 6), 50, LineBehavior.Return);

        var model = await BuildAsync(new(2037, 1, 1), new(2037, 3, 31));
        var summary = await WithAsync(sp => sp.GetRequiredService<SalesSummaryService>()
            .BuildAsync(new SalesSummaryQuery(new(2037, 1, 1), new(2037, 3, 31), SalesSummaryAxis.Month)));

        Assert.Equal(model.Total.Amount, model.Months.Sum(m => m.Amount));
        Assert.Equal(model.Total.Count, model.Months.Sum(m => m.Count));
        Assert.Equal(summary.Total.Amount, model.Total.Amount);
        Assert.Equal(summary.Total.Count, model.Total.Count);
        Assert.Equal(summary.Groups.Select(g => g.Amounts.Amount), model.Months.Where(m => m.Amount != 0).Select(m => m.Amount));
    }

    [Fact]
    public async Task まとめて作った集計は1つずつ作った集計と同じ結果になる()
    {
        var customer = await CustomerAsync("T-DB43");
        await SaleAsync(customer, new(2038, 1, 5), 1_000);
        await SaleAsync(customer, new(2038, 2, 5), 300, productCode: "P-2002");
        await SaleAsync(customer, new(2038, 2, 6), 50, LineBehavior.Return);
        await SaleAsync(customer, new(2037, 2, 5), 700);
        var from = new DateOnly(2038, 1, 1);
        var to = new DateOnly(2038, 3, 31);
        SalesSummaryQuery[] queries =
        [
            new(from, to, SalesSummaryAxis.Month, Compare: true),
            new(from, to, SalesSummaryAxis.Customer),
            new(from, to, SalesSummaryAxis.Product),
            new(from, to, SalesSummaryAxis.Customer, SalesSummaryAxis.Product, Compare: true),
        ];

        var many = await WithAsync(sp => sp.GetRequiredService<SalesSummaryService>().BuildManyAsync(queries));
        var single = new List<SalesSummaryModel>();
        foreach (var query in queries)
        {
            single.Add(await WithAsync(sp => sp.GetRequiredService<SalesSummaryService>().BuildAsync(query)));
        }

        Assert.Equal(JsonSerializer.Serialize(single), JsonSerializer.Serialize(many));
    }

    [Fact]
    public async Task ダッシュボードの問い合わせは売上集計を3回作るより少ない()
    {
        await SaleAsync(await CustomerAsync("T-DB44"), new(2045, 1, 5), 1_000);
        var counter = new QueryCounter();
        var connection = Factory.Services.GetRequiredService<IConfiguration>().GetConnectionString(BusinessCore.Infrastructure.DependencyInjection.ConnectionStringName);
        var options = new DbContextOptionsBuilder<BusinessCoreDbContext>().UseSqlServer(connection).AddInterceptors(counter).Options;
        await using var db = new BusinessCoreDbContext(options);
        var summary = new SalesSummaryService(db, Factory.Services.GetRequiredService<ISalesSummaryRenderer>());

        await new SalesDashboardService(summary).BuildAsync(new(2045, 1, 1), new(2045, 3, 31));
        var dashboard = counter.Count;
        var dashboardSlipReads = counter.SlipReads;

        // 同じ3つの集計を1つずつ作ったときの回数と比べる。
        counter.Reset();
        var (from, to) = (new DateOnly(2045, 1, 1), new DateOnly(2045, 3, 31));
        await summary.BuildAsync(new SalesSummaryQuery(from, to, SalesSummaryAxis.Month, Compare: true));
        await summary.BuildAsync(new SalesSummaryQuery(from, to, SalesSummaryAxis.Customer));
        await summary.BuildAsync(new SalesSummaryQuery(from, to, SalesSummaryAxis.Product));
        var separate = counter.Count;
        var separateSlipReads = counter.SlipReads;

        // 売上の元データは、（明細ごとか、前年同期か）の組ごとに1回だけ読む（月別の今期と前年同期、商品別の明細ごと＝3回。得意先別は月別の今期を使い回す）。
        // 1つずつ作ると、同じデータを読み直して4回になる。
        Assert.Equal(3, dashboardSlipReads);
        Assert.Equal(4, separateSlipReads);
        Assert.True(dashboard < separate, $"問い合わせが減っていません（まとめて{dashboard}回、1つずつ{separate}回）。");
    }

    /// <summary>実行された問い合わせ（SQL）の回数を数える。</summary>
    private sealed class QueryCounter : DbCommandInterceptor
    {
        private int _count;
        private int _slipReads;

        /// <summary>これまでに実行された問い合わせの回数。</summary>
        public int Count => _count;

        /// <summary>これまでに実行された問い合わせのうち、売上伝票を読んだ回数（売上の元データを読んだ回数）。</summary>
        public int SlipReads => _slipReads;

        /// <summary>回数を0に戻す。</summary>
        public void Reset()
        {
            _count = 0;
            _slipReads = 0;
        }

        /// <inheritdoc/>
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _count);
            if (command.CommandText.Contains("[SalesSlips]", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref _slipReads);
            }

            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    [Theory]
    [InlineData("2031-03-31", "2031-01-01", "以前")]
    [InlineData("2020-01-01", "2025-12-31", "60か月")]
    [InlineData("9999-01-01", "9999-12-31", "年の間")]
    [InlineData("0001-01-01", "0001-12-31", "年の間")]
    public async Task 期間が正しくないと業務エラーにする(string from, string to, string message)
    {
        var ex = await Assert.ThrowsAsync<DomainException>(() => BuildAsync(DateOnly.Parse(from), DateOnly.Parse(to)));

        Assert.Contains(message, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 未ログインでAPIを呼ぶとログイン画面ではなく401を返す()
    {
        var response = await NewClient().GetAsync(new Uri("/api/sales-dashboard", UriKind.Relative));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    [Fact]
    public async Task 権限のない人がAPIを呼ぶと403を返す()
    {
        var client = await NoPermissionClientAsync();

        var response = await client.GetAsync(new Uri("/api/sales-dashboard", UriKind.Relative));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task 権限のある人はJSONを受け取れて項目名は小文字始まり()
    {
        var customer = await CustomerAsync("T-DB40");
        await SaleAsync(customer, new(2034, 1, 10), 1_000);
        var client = NewClient();
        await client.DemoLoginAsync("sales@demo.local");

        var response = await client.GetAsync(new Uri("/api/sales-dashboard?from=2034-01-01&to=2034-03-31", UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("2034-01-01", json.GetProperty("from").GetString());
        Assert.Equal(3, json.GetProperty("months").GetArrayLength());
        Assert.Equal("2034-01", json.GetProperty("months")[0].GetProperty("month").GetString());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("months")[0].GetProperty("percent").ValueKind);
        Assert.True(json.GetProperty("total").GetProperty("amount").GetDecimal() >= 1_000m);
        Assert.True(json.TryGetProperty("topCustomers", out _));
        Assert.True(json.TryGetProperty("topProducts", out _));

        // TypeScript 側が読む見本（tools/sales-dashboard/tests/contract）と、項目名がそろっていること。
        Assert.Equal(PropertyPaths(ReadContract(), string.Empty), PropertyPaths(json, string.Empty));
    }

    /// <summary>TypeScript 側のテストが読む、JSON の見本。項目名の食い違いを、両側のテストで見つける。</summary>
    private static JsonElement ReadContract()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "tools", "sales-dashboard")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        var path = Path.Combine(directory.FullName, "tools", "sales-dashboard", "tests", "contract", "sales-dashboard.json");
        return JsonDocument.Parse(File.ReadAllText(path)).RootElement.Clone();
    }

    /// <summary>JSON の項目の道筋（<c>months[].percent</c> のような形）を、値の中身に関係なく並べる。配列は先頭の要素で代表させる。</summary>
    /// <param name="element">調べる JSON。</param>
    /// <param name="prefix">ここまでの道筋。</param>
    /// <returns>項目の道筋の並び（辞書順）。</returns>
    private static List<string> PropertyPaths(JsonElement element, string prefix)
    {
        var paths = new List<string>();
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                var path = prefix.Length == 0 ? property.Name : $"{prefix}.{property.Name}";
                paths.Add(path);
                paths.AddRange(PropertyPaths(property.Value, path));
            }
        }
        else if (element.ValueKind == JsonValueKind.Array && element.GetArrayLength() > 0)
        {
            paths.AddRange(PropertyPaths(element[0], prefix + "[]"));
        }

        paths.Sort(StringComparer.Ordinal);
        return paths;
    }

    [Fact]
    public async Task 期間を省略すると直近12か月を返す()
    {
        var client = NewClient();
        await client.DemoLoginAsync("sales@demo.local");

        var json = await client.GetFromJsonAsync<JsonElement>(new Uri("/api/sales-dashboard", UriKind.Relative));

        Assert.Equal(12, json.GetProperty("months").GetArrayLength());
    }

    [Theory]
    [InlineData("from=2031-03-31&to=2031-01-01")]
    [InlineData("from=2020-01-01&to=2031-01-01")]
    [InlineData("from=9999-01-01&to=9999-12-31")]
    [InlineData("to=0001-05-01")]
    public async Task 期間が正しくないと400と理由を返す(string query)
    {
        var client = NewClient();
        await client.DemoLoginAsync("sales@demo.local");

        var response = await client.GetAsync(new Uri($"/api/sales-dashboard?{query}", UriKind.Relative));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(string.IsNullOrEmpty(problem.GetProperty("detail").GetString()));
    }

    [Fact]
    public async Task 日付の形が違うと400を返す()
    {
        var client = NewClient();
        await client.DemoLoginAsync("sales@demo.local");

        var response = await client.GetAsync(new Uri("/api/sales-dashboard?from=abc", UriKind.Relative));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ダッシュボードの画面は権限のある人に開き入れ物とスクリプトを含む()
    {
        var client = NewClient();
        await client.DemoLoginAsync("sales@demo.local");

        var html = await client.GetStringAsync(new Uri("/Dashboard", UriKind.Relative));

        Assert.Contains("id=\"dashboard-root\"", html, StringComparison.Ordinal);
        Assert.Contains("/dashboard/dashboard.js", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ダッシュボードの画面は権限のない人にはアクセス拒否になり未ログインならログインへ飛ぶ()
    {
        var anonymous = await NewClient().GetAsync(new Uri("/Dashboard", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Redirect, anonymous.StatusCode);
        Assert.Contains("/Account/Login", anonymous.Headers.Location!.ToString(), StringComparison.Ordinal);

        var client = await NoPermissionClientAsync();
        var denied = await client.GetAsync(new Uri("/Dashboard", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Redirect, denied.StatusCode);
        Assert.Contains("AccessDenied", denied.Headers.Location!.ToString(), StringComparison.Ordinal);
    }
}
