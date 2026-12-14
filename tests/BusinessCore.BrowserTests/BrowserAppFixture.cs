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
            builder.UseSetting("Demo:Enabled", "true");
            builder.UseSetting("Demo:AllowImageUpload", "true");
        }
    }
}

/// <summary>ブラウザのテストは、アプリのサーバー・ブラウザ・カバレッジを1つにまとめて使う。</summary>
[CollectionDefinition("Browser")]
public sealed class BrowserTestGroup : ICollectionFixture<BrowserAppFixture>;
