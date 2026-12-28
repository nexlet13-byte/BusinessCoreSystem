using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using BusinessCore.Infrastructure.Persistence.Seed;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Testcontainers.MsSql;

namespace BusinessCore.BrowserTests;

/// <summary>
/// ブラウザ（Playwright）から操作するために、アプリを本物の HTTP サーバー（Kestrel）で起動する。
/// データベースは結合テストと同じ考え方：環境変数 BUSINESSCORE_TEST_CONNECTION があればその SQL Server、
/// なければ Testcontainers のコンテナ。テスト用データベースは終了時に削除する。
/// ブラウザは、環境変数 BROWSER_CHANNEL（例：msedge）があればその既存ブラウザ、なければ Playwright が取得した Chromium。
/// </summary>
// 破棄は IAsyncLifetime.DisposeAsync で行う（xUnit が呼ぶ）ため、CA1001 は対象外にする。
#pragma warning disable CA1001
public sealed class BrowserAppFixture : IAsyncLifetime
{
    private const string ExternalConnectionVariable = "BUSINESSCORE_TEST_CONNECTION";

    private readonly string _databaseName = $"BusinessCoreBrowser_{Guid.NewGuid():N}";
    private MsSqlContainer? _container;
    private string _connectionString = string.Empty;
    private ServerFactory? _factory;
    private IPlaywright? _playwright;

    public string BaseUrl { get; private set; } = string.Empty;

    public IBrowser Browser { get; private set; } = null!;

    /// <summary>環境変数 JS_COVERAGE_OUT に出力先（lcov ファイル）があるときだけ、画面の JavaScript のカバレッジを集める。</summary>
    public JsCoverage Coverage { get; } = new();

    private readonly List<(IPage Page, IAsyncDisposable Handle)> _tracked = [];

    /// <summary>
    /// 画面で起きた異常（JavaScript のエラー、ブラウザのエラー・警告、失敗した通信、400 以上の応答）の記録。
    /// CI でだけ起きる不安定な失敗の原因を調べるために、テストの終了時にファイルへ書き出す。
    /// </summary>
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _diagnostics = new();

    /// <summary>異常の記録に1行足す。</summary>
    /// <param name="page">起きたページ。</param>
    /// <param name="kind">種類。</param>
    /// <param name="detail">内容。</param>
    private void Record(IPage page, string kind, string detail)
        => _diagnostics.Enqueue($"{DateTime.UtcNow:HH:mm:ss.fff} [{kind}] {page.Url} {detail}");

    /// <summary>ページの異常を、記録するように登録する。</summary>
    /// <param name="page">対象のページ。</param>
    private void WatchPage(IPage page)
    {
        page.PageError += (_, message) => Record(page, "pageerror", message);
        page.Console += (_, message) =>
        {
            if (message.Type is "error" or "warning")
            {
                Record(page, "console." + message.Type, message.Text);
            }
        };
        page.RequestFailed += (_, request) => Record(page, "requestfailed", $"{request.Method} {request.Url} {request.Failure}");
        page.Response += (_, response) =>
        {
            if (response.Status >= 400 && !response.Url.EndsWith("/favicon.ico", StringComparison.Ordinal))
            {
                Record(page, "response", $"{response.Status} {response.Url}");
            }
        };
    }

    public async Task InitializeAsync()
    {
        // CI の実行環境は遅いことがあり、初回の検索などが既定の5秒を超えるので、待つ時間を延ばす。
        Assertions.SetDefaultExpectTimeout(15_000);

        var external = Environment.GetEnvironmentVariable(ExternalConnectionVariable);
        string serverConnection;
        if (!string.IsNullOrWhiteSpace(external))
        {
            serverConnection = external;
        }
        else
        {
            _container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();
            await _container.StartAsync();
            serverConnection = _container.GetConnectionString();
        }

        _connectionString = new SqlConnectionStringBuilder(serverConnection)
        {
            InitialCatalog = _databaseName,
            TrustServerCertificate = true,
        }.ConnectionString;

        _factory = new ServerFactory(_connectionString);
        _factory.StartServer();
        BaseUrl = _factory.ServerAddress;
        await _factory.Services.GetRequiredService<DemoDataSeeder>().SeedAsync();

        _playwright = await Playwright.CreateAsync();
        Browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Headless = true,
            // 画面を移動するたびに V8 の計測値が消えないよう、移動ごとにレンダラーを作り直す RenderDocument を無効にする。
            Args = ["--disable-features=RenderDocument,ProactivelySwapBrowsingInstance,BackForwardCache", "--disable-site-isolation-trials"],
            Channel = Environment.GetEnvironmentVariable("BROWSER_CHANNEL"),
        });
    }

    /// <summary>デモユーザーとしてログイン済みのページを開く。</summary>
    public async Task<IPage> OpenAsAsync(string userName = "admin@demo.local")
    {
        var context = await Browser.NewContextAsync(new BrowserNewContextOptions { Locale = "ja-JP" });
        var page = await context.NewPageAsync();
        WatchPage(page);
        if (Environment.GetEnvironmentVariable("JS_COVERAGE_OUT") is not null)
        {
            _tracked.Add((page, await JsCoverage.StartAsync(page, Coverage, BaseUrl)));
        }

        await page.GotoAsync(BaseUrl + "/Account/Login");
        await page.Locator($"form[action$='/Account/DemoLogin'] input[name='userName'][value='{userName}']")
            .Locator("xpath=ancestor::form").Locator("button").ClickAsync();
        await page.WaitForURLAsync(url => !url.Contains("/Account/Login", StringComparison.Ordinal));
        return page;
    }

    /// <summary>輸出免税の取引の得意先を1件登録して、そのコードを返す（得意先を選ぶと取引のチェックが入る確認に使う）。</summary>
    /// <returns>得意先コード。</returns>
    public async Task<string> ExportCustomerCodeAsync()
    {
        const string code = "BX-EXPORT";
        await using var scope = _factory!.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BusinessCore.Infrastructure.Persistence.BusinessCoreDbContext>();
        if (!await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AnyAsync(db.Customers, c => c.Code == code))
        {
            db.Customers.Add(new BusinessCore.Domain.Masters.Customer
            {
                Code = code, Name = "海外商事", ClosingDayValues = [20], IsExportTrade = true,
            });
            await db.SaveChangesAsync();
        }

        return code;
    }

    /// <summary>単価が税込（1,100円、標準税率）の商品を1件登録して、そのコードを返す（商品を選ぶと「税込」チェックが入る確認に使う）。</summary>
    /// <returns>商品コード。</returns>
    public Task<string> InclusiveProductCodeAsync() => EnsureInclusiveProductAsync("BX-INCL", BusinessCore.Domain.Tax.TaxCategory.Standard, 1_100);

    /// <summary>単価が税込（1,080円、軽減税率）の商品を1件登録して、そのコードを返す。</summary>
    /// <returns>商品コード。</returns>
    public Task<string> InclusiveReducedProductCodeAsync() => EnsureInclusiveProductAsync("BX-INCL8", BusinessCore.Domain.Tax.TaxCategory.Reduced, 1_080);

    private async Task<string> EnsureInclusiveProductAsync(string code, BusinessCore.Domain.Tax.TaxCategory category, decimal price)
    {
        await using var scope = _factory!.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BusinessCore.Infrastructure.Persistence.BusinessCoreDbContext>();
        if (!await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AnyAsync(db.Products, p => p.Code == code))
        {
            var unitId = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.FirstAsync(
                System.Linq.Queryable.Select(db.Units, u => u.Id));
            db.Products.Add(new BusinessCore.Domain.Masters.Product
            {
                Code = code, Name = "税込の商品", UnitId = unitId, UnitPrice = price, TaxCategory = category, IsPriceTaxInclusive = true,
            });
            await db.SaveChangesAsync();
        }

        return code;
    }

    /// <summary>
    /// 基準単位のほかに「ケース」（1ケース12）を持ち、主要単位がケースの商品を1件登録して、そのコードを返す。
    /// </summary>
    /// <returns>商品コード。</returns>
    public async Task<string> PrimaryCaseProductCodeAsync()
    {
        const string code = "BX-PRIM";
        await using var scope = _factory!.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BusinessCore.Infrastructure.Persistence.BusinessCoreDbContext>();
        if (!await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AnyAsync(db.Products, p => p.Code == code))
        {
            var units = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToDictionaryAsync(
                db.Units, u => u.Name, u => u.Id);
            var product = new BusinessCore.Domain.Masters.Product
            {
                Code = code, Name = "主要単位がケースの商品", UnitId = units["箱"], UnitPrice = 100, PrimaryUnitId = units["ケース"],
            };
            db.Products.Add(product);
            db.ProductUnits.Add(new BusinessCore.Domain.Masters.ProductUnit
            {
                Product = product, UnitId = units["ケース"], ConversionQuantity = 12, DisplayOrder = 1,
            });
            await db.SaveChangesAsync();
        }

        return code;
    }

    private readonly SemaphoreSlim _orderLock = new(1, 1);
    private int _multiUnitOrderId;

    /// <summary>単位の違う明細（緑茶のケース）がある受注を、画面から1件登録して、その受注番号（Id）を返す。数量の切り替えや出荷の画面に使う。</summary>
    public async Task<int> MultiUnitOrderIdAsync()
    {
        await _orderLock.WaitAsync();
        try
        {
            if (_multiUnitOrderId != 0)
            {
                return _multiUnitOrderId;
            }

            var page = await OpenAsAsync();
            await page.GotoAsync(BaseUrl + "/SalesOrders/Create");
            await page.Locator(".js-customer .js-lookup-code").FillAsync("C0001");
            await page.Locator(".js-customer .js-lookup-code").PressAsync("Enter");
            await Assertions.Expect(page.Locator(".js-customer .js-lookup-name")).Not.ToBeEmptyAsync();
            var row = page.Locator("#orderLines tbody tr").First;
            await row.Locator(".js-lookup-code").FillAsync("P-1002");
            await row.Locator(".js-lookup-code").PressAsync("Enter");
            await Assertions.Expect(row.Locator(".js-tax")).Not.ToBeEmptyAsync();
            await row.Locator("input[name$='.Quantity']").FillAsync("2");
            await row.Locator(".js-unit-select").SelectOptionAsync(new SelectOptionValue { Label = "ケース" });
            await page.Locator("#salesOrderForm button[type=submit]").ClickAsync();
            await page.WaitForURLAsync(url => url.Contains("/SalesOrders/Details/", StringComparison.Ordinal));
            _multiUnitOrderId = int.Parse(page.Url[(page.Url.LastIndexOf('/') + 1)..], System.Globalization.CultureInfo.InvariantCulture);
            return _multiUnitOrderId;
        }
        finally
        {
            _orderLock.Release();
        }
    }

    public async Task DisposeAsync()
    {
        foreach (var (page, handle) in _tracked)
        {
            if (!page.IsClosed)
            {
                await handle.DisposeAsync();
            }
        }

        var coverageOut = Environment.GetEnvironmentVariable("JS_COVERAGE_OUT");
        if (coverageOut is not null)
        {
            var dir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../src/BusinessCore.Web/wwwroot/js"));
            await File.WriteAllTextAsync(coverageOut, Coverage.ToLcov(dir));

            // 画面の異常の記録も、同じ場所（CI では結果として保存される）へ書き出す。
            var diagnosticsPath = Path.Combine(Path.GetDirectoryName(coverageOut)!, "browser-diagnostics.txt");
            await File.WriteAllLinesAsync(diagnosticsPath, _diagnostics);
        }

        if (Browser is not null)
        {
            await Browser.DisposeAsync();
        }

        _playwright?.Dispose();

        _factory?.Dispose();

        if (_container is not null)
        {
            await _container.DisposeAsync();
            return;
        }

        SqlConnection.ClearAllPools();
        var master = new SqlConnectionStringBuilder(_connectionString) { InitialCatalog = "master" }.ConnectionString;
        await using var connection = new SqlConnection(master);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            IF DB_ID('{_databaseName}') IS NOT NULL
            BEGIN
                ALTER DATABASE [{_databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                DROP DATABASE [{_databaseName}];
            END
            """;
        await command.ExecuteNonQueryAsync();
    }

    private sealed class ServerFactory : WebApplicationFactory<Program>
    {
        private readonly string _connectionString;

        public ServerFactory(string connectionString)
        {
            _connectionString = connectionString;
            // .NET 10：メモリ内ではなく、本物の Kestrel（空きポート）で起動する。
            UseKestrel(0);
        }

        public string ServerAddress => ClientOptions.BaseAddress.ToString().TrimEnd('/');

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            // 静的ファイル（wwwroot）をブラウザへ正しく配るため、Development で起動する（Testing では Content-Type が付かず、スクリプトが動かない）。
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:BusinessCore", _connectionString);
            builder.UseSetting("Database:MigrateOnStartup", "true");
            builder.UseSetting("Database:SeedSampleData", "true");
            // デモの取引は、下の SeedAsync() だけで作る（履歴を入れると、出荷済みの受注が増えて受注の探し方が変わる）。
            builder.UseSetting("Database:SeedDemoData", "false");
            builder.UseSetting("Database:SeedDemoHistory", "false");
            builder.UseSetting("Demo:Enabled", "true");
            builder.UseSetting("Demo:AllowImageUpload", "true");
        }
    }
}

/// <summary>ブラウザのテストは、アプリのサーバー・ブラウザ・カバレッジを1つにまとめて使う。</summary>
[CollectionDefinition("Browser")]
public sealed class BrowserTestGroup : ICollectionFixture<BrowserAppFixture>;
