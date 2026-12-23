using System.Globalization;
using Microsoft.Playwright;

namespace BusinessCore.BrowserTests;

/// <summary>
/// 環境変数 RECORD_FLOW_DIR があるときだけ動く、README 用の操作の録画。
/// 受注 → 出荷・売上 → 請求締め → 入金 → 売掛金残高の流れを、実際の画面で操作して WebM に録画する
/// （GIF への変換は tools/record-flow/record-flow.ps1）。普段のテストの実行では、スキップされる。
/// </summary>
[Collection("Browser")]
public sealed class FlowRecordingTests(BrowserAppFixture app)
{
    /// <summary>画面を読みやすくするための、1つの場面の見せる時間（ミリ秒）。</summary>
    private const int Beat = 1_200;

    /// <summary>録画の保存先（環境変数）が指定されていないときは、スキップする <c>Fact</c>。</summary>
    private sealed class RecordingFactAttribute : FactAttribute
    {
        /// <summary>環境変数 RECORD_FLOW_DIR がなければスキップにする。</summary>
        public RecordingFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("RECORD_FLOW_DIR") is null)
            {
                Skip = "README 用の録画（環境変数 RECORD_FLOW_DIR があるときだけ動く）。";
            }
        }
    }

    /// <summary>コードを打って Enter を押し、名称が出るまで待つ。</summary>
    /// <param name="field">検索欄（コード、名称）の入れ物。</param>
    /// <param name="code">打つコード。</param>
    private static async Task TypeCodeAsync(ILocator field, string code)
    {
        var input = field.Locator(".js-lookup-code");
        await input.PressSequentiallyAsync(code, new() { Delay = 90 });
        await input.PressAsync("Enter");
        await Assertions.Expect(field.Locator(".js-lookup-name")).Not.ToBeEmptyAsync();
    }

    [RecordingFact]
    public async Task 受注から売掛金残高までの流れを録画する()
    {
        var outDir = Environment.GetEnvironmentVariable("RECORD_FLOW_DIR")!;
        Directory.CreateDirectory(outDir);
        var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions
        {
            Locale = "ja-JP",
            ViewportSize = new ViewportSize { Width = 1280, Height = 720 },
            RecordVideoDir = outDir,
            RecordVideoSize = new RecordVideoSize { Width = 1280, Height = 720 },
        });
        var page = await context.NewPageAsync();
        var today = DateOnly.FromDateTime(DateTime.Today);

        // 1. ログイン（デモユーザー）。
        await page.GotoAsync(app.BaseUrl + "/Account/Login");
        await page.WaitForTimeoutAsync(Beat);
        await page.Locator("form[action$='/Account/DemoLogin'] input[name='userName'][value='admin@demo.local']")
            .Locator("xpath=ancestor::form").Locator("button").ClickAsync();
        await page.WaitForURLAsync(url => !url.Contains("/Account/Login", StringComparison.Ordinal));
        await page.WaitForTimeoutAsync(Beat / 2);

        // 2. 受注の登録：得意先と商品をコードで入力して保存。
        await page.GotoAsync(app.BaseUrl + "/SalesOrders/Create");
        await TypeCodeAsync(page.Locator(".js-customer"), "C0001");
        var first = page.Locator("#orderLines tbody tr").First;
        await TypeCodeAsync(first.Locator(".js-lookup").First, "P-1001");
        await Assertions.Expect(first.Locator(".js-tax")).Not.ToBeEmptyAsync();
        await first.Locator("input[name$='.Quantity']").PressSequentiallyAsync("10", new() { Delay = 120 });
        await first.Locator("input[name$='.Quantity']").PressAsync("Tab");
        await Assertions.Expect(page.Locator("#totals")).ToContainTextAsync("合計");
        await page.WaitForTimeoutAsync(Beat);
        await page.Locator("#salesOrderForm button[type=submit]").ClickAsync();
        await page.WaitForURLAsync(url => url.Contains("/SalesOrders/Details/", StringComparison.Ordinal));
        var orderId = page.Url[(page.Url.LastIndexOf('/') + 1)..];
        await page.WaitForTimeoutAsync(Beat);

        // 3. 出荷・売上の登録 → 売上伝票の詳細（仕訳が自動でできる）。
        await page.GotoAsync(app.BaseUrl + "/SalesSlips/Create?orderId=" + orderId);
        await page.WaitForTimeoutAsync(Beat);
        await page.Locator("#salesSlipForm button[type=submit]").ClickAsync();
        await page.WaitForURLAsync(url => url.Contains("/SalesSlips/Details/", StringComparison.Ordinal));
        await page.WaitForTimeoutAsync(Beat * 2);
        await page.Mouse.WheelAsync(0, 600);
        await page.WaitForTimeoutAsync(Beat * 2);

        // 4. 請求締め：締日と得意先を指定して対象を表示し、締める → 請求書の詳細。
        // 末日締めの得意先なので、月末を締日にする（普段どおりの締めとして、対象に最初からチェックが付く）。
        var monthEnd = new DateOnly(today.Year, today.Month, DateTime.DaysInMonth(today.Year, today.Month));
        var closing = $"{app.BaseUrl}/Invoices/Closing?closingDate={monthEnd:yyyy-MM-dd}&customerCodeFrom=C0001&customerCodeTo=C0001";
        await page.GotoAsync(closing);
        await Assertions.Expect(page.Locator("[data-billed='C0001']")).Not.ToBeEmptyAsync();
        var billed = (await page.Locator("[data-billed='C0001']").InnerTextAsync()).Replace(",", string.Empty, StringComparison.Ordinal);
        await page.WaitForTimeoutAsync(Beat * 2);
        await page.Locator(".js-close-submit").ClickAsync();
        await page.Locator("#confirmModalOk").ClickAsync();
        await page.WaitForURLAsync(url => url.Contains("/Invoices/Closed", StringComparison.Ordinal));
        await page.WaitForTimeoutAsync(Beat);
        await page.Locator("table a[href*='/Invoices/Details/']").First.ClickAsync();
        await page.WaitForURLAsync(url => url.Contains("/Invoices/Details/", StringComparison.Ordinal));
        await page.WaitForTimeoutAsync(Beat * 2);

        // 5. 入金の登録（振込）。請求額と同じ金額。
        await page.GotoAsync(app.BaseUrl + "/Receipts/Create");
        await TypeCodeAsync(page.Locator(".js-customer"), "C0001");
        await page.Locator("#receiptLines .js-money").First.PressSequentiallyAsync(billed, new() { Delay = 90 });
        await page.Locator("#receiptLines .js-bank-account").First.SelectOptionAsync(new SelectOptionValue { Index = 1 });
        await page.WaitForTimeoutAsync(Beat);
        await page.Locator("#receiptForm button[type=submit]").ClickAsync();
        await page.WaitForURLAsync(url => url.Contains("/Receipts/Details/", StringComparison.Ordinal));
        await page.WaitForTimeoutAsync(Beat * 2);

        // 6. 売掛金残高一覧表：入金のあとの残高。
        await page.GotoAsync($"{app.BaseUrl}/ReceivableBalances?month={today:yyyy-MM}&customerCodeFrom=C0001&customerCodeTo=C0001");
        await Assertions.Expect(page.Locator("table tbody tr").First).ToContainTextAsync("みなと食品");
        await page.WaitForTimeoutAsync(Beat * 3);

        var video = page.Video!;
        await context.CloseAsync();
        File.Move(await video.PathAsync(), Path.Combine(outDir, "flow.webm"), overwrite: true);
    }
}
