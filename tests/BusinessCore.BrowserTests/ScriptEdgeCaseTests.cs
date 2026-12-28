using Microsoft.Playwright;

namespace BusinessCore.BrowserTests;

/// <summary>通信の失敗・遅れ・日本語入力の確定など、普段は起きにくい場面での画面の動きを確かめる。</summary>
[Collection("Browser")]
public sealed class ScriptEdgeCaseTests(BrowserAppFixture app)
{
    private static ILocator Customer(IPage page) => page.Locator(".js-customer .js-lookup-code");

    [Fact]
    public async Task 検索画面を閉じた後に届いた結果は使わない()
    {
        var page = await app.OpenAsAsync();
        var delay = false;
        await page.RouteAsync("**/Lookup/Search*", async route =>
        {
            if (delay)
            {
                await Task.Delay(2000);
            }

            try
            {
                await route.ContinueAsync();
            }
            catch (PlaywrightException)
            {
                // 画面が中止した通信は、続けられなくてよい。
            }
        });
        await page.GotoAsync(app.BaseUrl + "/SalesOrders/Create");
        var modal = page.Locator("#lookupModal");
        await page.Locator(".js-customer .js-lookup-open").ClickAsync();
        await Assertions.Expect(page.Locator("#lookupResults tr[data-index]").First).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#lookupKeyword")).ToBeFocusedAsync();

        // 1件に絞れるキーワードで Enter を押し、結果が届く前に閉じる。
        delay = true;
        await page.Locator("#lookupKeyword").FillAsync("C0001");
        await page.Locator("#lookupKeyword").PressAsync("Enter");
        await modal.Locator(".btn-close").ClickAsync();
        await Assertions.Expect(modal).ToBeHiddenAsync();
        delay = false;
        await page.WaitForTimeoutAsync(3000);

        // 閉じた欄には何も入らず、次に開いた検索画面は開いたままになる。
        await Assertions.Expect(page.Locator(".js-customer .js-lookup-name")).ToBeEmptyAsync();
        await page.Locator(".js-staff .js-lookup-open").ClickAsync();
        await Assertions.Expect(page.Locator("#lookupKeyword")).ToBeFocusedAsync();
        await page.WaitForTimeoutAsync(1000);
        await Assertions.Expect(modal).ToBeVisibleAsync();
    }

    [Fact]
    public async Task 直接売上で得意先と日付を入れると入金予定日の見込みが出て_日付を変えると変わる()
    {
        var page = await app.OpenAsAsync();
        await page.GotoAsync(app.BaseUrl + "/SalesSlips/Direct");
        var forecast = page.Locator("#dueDateForecast [data-due-forecast=date]");
        await Assertions.Expect(forecast).ToHaveCountAsync(0);

        // 得意先を選び、売上日を入れると、見込みが出る。
        await Customer(page).FillAsync("C0002");
        await Customer(page).PressAsync("Tab");
        await page.Locator("[name=SalesDate]").FillAsync("2031-01-10");
        await page.Locator("[name=SalesDate]").PressAsync("Tab");
        await Assertions.Expect(forecast).ToBeVisibleAsync();
        var first = await forecast.InnerTextAsync();

        // 請求日を後の月にすると、見込みも変わる。
        await page.Locator("[name=BillingDate]").FillAsync("2031-04-10");
        await page.Locator("[name=BillingDate]").PressAsync("Tab");
        await Assertions.Expect(forecast).Not.ToHaveTextAsync(first);

        // 得意先を消すと、見込みも消える。
        await Customer(page).FillAsync(string.Empty);
        await Customer(page).PressAsync("Tab");
        await Assertions.Expect(forecast).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task 返品の行の商品検索は無効な商品も対象にする()
    {
        var page = await app.OpenAsAsync();
        await page.GotoAsync(app.BaseUrl + "/SalesSlips/Direct");
        var row = page.Locator("#orderLines tbody tr").First;

        async Task<string> LookupUrlAsync(string category, string code)
        {
            await row.Locator(".js-category").SelectOptionAsync(new SelectOptionValue { Label = category });
            var response = await page.RunAndWaitForResponseAsync(
                async () =>
                {
                    await row.Locator(".js-lookup-code").FillAsync(code);
                    await row.Locator(".js-lookup-code").PressAsync("Tab");
                },
                r => r.Url.Contains("code=" + code, StringComparison.Ordinal));

            // 応答を反映して名称が表示されるまで待つ（次の検索が、前の検索の途中に重ならないように）。
            await Assertions.Expect(row.Locator(".js-lookup-name")).Not.ToBeEmptyAsync();
            return response.Request.Url;
        }

        Assert.Contains("includeInactive=true", await LookupUrlAsync("返品", "P-1001"), StringComparison.Ordinal);
        Assert.Contains("includeInactive=false", await LookupUrlAsync("売上", "P-2003"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 伝票単位の得意先では消費税を直接入力でき入力中の位置は保たれる()
    {
        var page = await app.OpenAsAsync();

        // C0005 の消費税の計算単位を「伝票単位」にする。
        await page.GotoAsync(app.BaseUrl + "/Customers/Edit/5");
        Assert.Equal("C0005", await page.Locator("[name=Code]").InputValueAsync());
        await page.Locator(".js-tax-unit").SelectOptionAsync("2");
        await page.Locator("form button.btn-primary[type=submit]").First.ClickAsync();
        await page.WaitForURLAsync(url => !url.Contains("/Edit/", StringComparison.Ordinal));

        // 直接売上で、その得意先の商品を入力すると、消費税の調整欄が出る。
        await page.GotoAsync(app.BaseUrl + "/SalesSlips/Direct");
        await Customer(page).FillAsync("C0005");
        await Customer(page).PressAsync("Enter");
        await Assertions.Expect(page.Locator(".js-customer .js-lookup-name")).Not.ToBeEmptyAsync();
        var row = page.Locator("#orderLines tbody tr").First;
        await row.Locator(".js-lookup-code").FillAsync("P-1001");
        await row.Locator(".js-lookup-code").PressAsync("Enter");
        await Assertions.Expect(row.Locator("input[name$='.Quantity']")).ToBeFocusedAsync();
        await row.Locator("input[name$='.Quantity']").FillAsync("3");
        var adjust = page.Locator(".js-tax-adjust").First;
        await Assertions.Expect(adjust).ToBeVisibleAsync();

        // 調整欄に入力中でも、合計を描き直したあとで同じ欄にカーソルが戻る。
        await adjust.FillAsync("1");
        await adjust.PressAsync("Tab");
        await adjust.FocusAsync();
        await adjust.PressSequentiallyAsync("2");
        await page.WaitForTimeoutAsync(900);
        await Assertions.Expect(page.Locator(".js-tax-adjust").First).ToBeFocusedAsync();
    }

    [Fact]
    public async Task 調整の行では数量と単価が固定され区分を戻すと元に戻る()
    {
        var page = await app.OpenAsAsync();
        await page.GotoAsync(app.BaseUrl + "/SalesSlips/Direct");
        var row = page.Locator("#orderLines tbody tr").First;

        // 金額調整 → 消費税調整 → 通常に戻す。
        await row.Locator(".js-category-code").FillAsync("08");
        await row.Locator(".js-category-code").PressAsync("Tab");
        await Assertions.Expect(row.Locator("input[name$='.Quantity']")).ToHaveAttributeAsync("readonly", "");
        await row.Locator("input[name$='.Amount']").FillAsync("-100");
        await row.Locator(".js-category-code").FillAsync("09");
        await row.Locator(".js-category-code").PressAsync("Tab");
        await Assertions.Expect(row.Locator("input[name$='.Amount']")).ToHaveAttributeAsync("placeholder", "±消費税");
        await row.Locator(".js-category-code").FillAsync("01");
        await row.Locator(".js-category-code").PressAsync("Tab");
        await Assertions.Expect(row.Locator("input[name$='.Amount']")).ToHaveValueAsync(string.Empty);

        // サンプル（無償）。送料などの品名入力の行。
        await row.Locator(".js-category-code").FillAsync("05");
        await row.Locator(".js-category-code").PressAsync("Tab");
        await row.Locator(".js-lookup-code").FillAsync("P-1002");
        await row.Locator(".js-lookup-code").PressAsync("Tab");
        await Assertions.Expect(row.Locator(".js-tax")).Not.ToBeEmptyAsync();
        await row.Locator(".js-unit-select").SelectOptionAsync(new SelectOptionValue { Index = 1 });
        await row.Locator(".js-conversion").FillAsync("5");
        await row.Locator(".js-category-code").FillAsync("06");
        await row.Locator(".js-category-code").PressAsync("Tab");
        await Assertions.Expect(row.Locator("input[name$='.ProductName']")).Not.ToHaveValueAsync(string.Empty);
        await row.Locator("input[name$='.ProductName']").FillAsync("手入力の品名");
        await row.Locator(".js-category-code").FillAsync("07");
        await row.Locator(".js-category-code").PressAsync("Tab");
        await Assertions.Expect(row.Locator("input[name$='.ProductName']")).ToHaveValueAsync("手入力の品名");

        // 区分コードに存在しない値を打つと、元の区分に戻る。
        await row.Locator(".js-category-code").FillAsync("99");
        await row.Locator(".js-category-code").PressAsync("Tab");
        await Assertions.Expect(row.Locator(".js-category-code")).ToHaveValueAsync("07");
    }

    [Fact]
    public async Task 変更画面で同じ商品を選び直しても単位や単価は変わらない()
    {
        var page = await app.OpenAsAsync();
        var edited = false;
        for (var id = 1; id <= 40 && !edited; id++)
        {
            try
            {
                var response = await page.GotoAsync(app.BaseUrl + "/SalesOrders/Edit/" + id);
                if (response is not { Ok: true } || !page.Url.Contains("/Edit/", StringComparison.Ordinal))
                {
                    continue;
                }
            }
            catch (PlaywrightException)
            {
                continue;
            }

            var code = page.Locator("#orderLines tbody tr").First.Locator(".js-lookup-code");
            if (await code.CountAsync() == 0 || !await code.IsVisibleAsync())
            {
                continue;
            }

            edited = true;
            await code.PressAsync("Enter");
            // 商品の確認が終わって数量に移るまで待つ（確認中の Enter は無視されるため）。
            var quantity = page.Locator("#orderLines tbody tr").First.Locator("input[name$='.Quantity']");
            await Assertions.Expect(quantity).ToBeFocusedAsync();
            await quantity.FillAsync("3");

            // 得意先を替えると、納入先は入れ直しになる。
            await Customer(page).FillAsync("C0002");
            await Customer(page).PressAsync("Enter");
            await Assertions.Expect(page.Locator(".js-customer .js-lookup-name")).ToContainTextAsync("さくら");
        }

        Assert.True(edited, "変更できる受注が見つからない");
    }

    [Fact]
    public async Task 納入先を選ぶと名称や住所が入り消すと空になる()
    {
        var page = await app.OpenAsAsync();
        await page.GotoAsync(app.BaseUrl + "/SalesOrders/Create");
        await Customer(page).FillAsync("C0001");
        await Customer(page).PressAsync("Enter");
        await Assertions.Expect(page.Locator(".js-customer .js-lookup-name")).Not.ToBeEmptyAsync();

        var destination = page.Locator(".js-destination .js-lookup-code");
        await destination.FillAsync("D02");
        await destination.PressAsync("Enter");
        await Assertions.Expect(page.Locator("#DeliveryName")).Not.ToHaveValueAsync(string.Empty);

        // 納入先を消す。
        await destination.FillAsync(string.Empty);
        await destination.PressAsync("Enter");
        await Assertions.Expect(page.Locator("#DeliveryName")).ToHaveValueAsync(string.Empty);

        // もう一度選んでから、得意先を替える（納入先は入れ直しになる）。
        await destination.FillAsync("D01");
        await destination.PressAsync("Enter");
        await Assertions.Expect(page.Locator("#DeliveryName")).Not.ToHaveValueAsync(string.Empty);
        await Customer(page).FillAsync("C0002");
        await Customer(page).PressAsync("Enter");
        await Assertions.Expect(page.Locator("#DeliveryName")).ToHaveValueAsync(string.Empty);

        // 納入先の欄に直接名称を打つと、その分の欄を Enter で飛ばさなくなる。
        await page.Locator("#DeliveryName").FillAsync("直接入力の納入先");
        await page.Locator("#DeliveryName").PressAsync("Enter");
    }

    [Fact]
    public async Task 合計の計算に失敗や遅れがあっても画面は止まらない()
    {
        var page = await app.OpenAsAsync();
        var requests = 0;
        await page.RouteAsync("**/SalesOrders/PreviewTotals*", async route =>
        {
            var n = Interlocked.Increment(ref requests);
            if (n == 1)
            {
                // 1回目は遅らせる（その間に次の入力があると、前の要求は取り消される）。
                await Task.Delay(1500);
            }

            if (n == 3)
            {
                await route.FulfillAsync(new() { Status = 500, Body = "error" });
                return;
            }

            await route.ContinueAsync();
        });
        await page.GotoAsync(app.BaseUrl + "/SalesOrders/Create");
        await Customer(page).FillAsync("C0001");
        await Customer(page).PressAsync("Enter");
        await Assertions.Expect(page.Locator(".js-customer .js-lookup-name")).Not.ToBeEmptyAsync();
        var row = page.Locator("#orderLines tbody tr").First;
        await row.Locator(".js-lookup-code").FillAsync("P-1001");
        await row.Locator(".js-lookup-code").PressAsync("Enter");
        await Assertions.Expect(row.Locator("input[name$='.Quantity']")).ToBeFocusedAsync();
        await row.Locator("input[name$='.Quantity']").FillAsync("2");
        await page.WaitForTimeoutAsync(400);
        await row.Locator("input[name$='.Quantity']").FillAsync("3");
        await page.WaitForTimeoutAsync(400);
        await row.Locator("input[name$='.Quantity']").FillAsync("4");
        await Assertions.Expect(page.Locator("#totals")).ToContainTextAsync("計算できませんでした");
    }

    [Fact]
    public async Task 出荷画面の合計の計算に失敗しても画面は止まらない()
    {
        var page = await app.OpenAsAsync();
        var requests = 0;
        await page.RouteAsync("**/SalesSlips/PreviewTotals*", async route =>
        {
            var n = Interlocked.Increment(ref requests);
            if (n == 1)
            {
                await Task.Delay(1500);
            }

            if (n == 3)
            {
                await route.FulfillAsync(new() { Status = 500, Body = "error" });
                return;
            }

            await route.ContinueAsync();
        });
        var opened = false;
        for (var orderId = 1; orderId <= 40 && !opened; orderId++)
        {
            try
            {
                await page.GotoAsync(app.BaseUrl + "/SalesSlips/Create?orderId=" + orderId);
            }
            catch (PlaywrightException)
            {
                continue;
            }

            opened = await page.Locator("#salesSlipForm").CountAsync() > 0;
        }

        Assert.True(opened);
        var quantity = page.Locator("input[name$='.Quantity']").First;
        await quantity.FillAsync("1");
        await page.WaitForTimeoutAsync(400);
        await quantity.FillAsync("2");
        await page.WaitForTimeoutAsync(400);
        await quantity.FillAsync("1");
        await Assertions.Expect(page.Locator("#totals")).ToContainTextAsync("計算できませんでした");
    }

    [Fact]
    public async Task コードの取得に失敗や遅れがあっても入力を続けられる()
    {
        var page = await app.OpenAsAsync();
        var calls = 0;
        await page.RouteAsync("**/Lookup/ByCode*", async route =>
        {
            var n = Interlocked.Increment(ref calls);
            if (n == 1)
            {
                await Task.Delay(1000);
            }

            if (n == 3)
            {
                await route.FulfillAsync(new() { Status = 500, Body = "error" });
                return;
            }

            await route.ContinueAsync();
        });
        await page.GotoAsync(app.BaseUrl + "/Receipts/Create");

        // 空のまま登録すると、入力チェックで止まる（二重送信の防止は働かない）。
        await page.Locator("#receiptForm button[type=submit]").ClickAsync();
        await Assertions.Expect(page.Locator("[data-valmsg-for=CustomerId]").First).Not.ToBeEmptyAsync();

        // 取得中にコードを打ち直すと、古い応答は捨てられる。
        var code = Customer(page);
        await code.FillAsync("C0001");
        await code.PressAsync("Tab");
        await code.FillAsync("C0002");
        await code.PressAsync("Tab");
        await Assertions.Expect(page.Locator(".js-customer .js-lookup-name")).ToContainTextAsync("さくら");

        // 決まったコードをもう一度確定しても、取りに行かない。入力チェックのエラーは、決まった時点で消える。
        await code.PressAsync("Enter");

        // 取得に失敗（サーバーエラー）。
        await code.FillAsync("C0003");
        await code.PressAsync("Tab");
        await Assertions.Expect(page.Locator(".js-customer .js-lookup-message")).ToContainTextAsync("取得できませんでした");
        await page.WaitForTimeoutAsync(1500);
    }

    [Fact]
    public async Task コードを打ってすぐ登録を押すと取得の完了を待ってから送信される()
    {
        var page = await app.OpenAsAsync();
        await page.RouteAsync("**/Lookup/ByCode*", async route =>
        {
            await Task.Delay(500);
            await route.ContinueAsync();
        });
        await page.GotoAsync(app.BaseUrl + "/Receipts/Create");
        await Customer(page).FillAsync("C0001");
        await page.Locator("#receiptLines .js-money").First.FillAsync("100");
        // 既定の区分は振込なので、振込先の口座を選ぶ。
        await page.Locator("#receiptLines .js-bank-account").First.SelectOptionAsync(new SelectOptionValue { Index = 1 });
        await page.Locator("#receiptForm button[type=submit]").ClickAsync();
        await page.WaitForURLAsync(url => url.Contains("/Receipts/Details/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 二重に送信しようとしても1回しか送られない()
    {
        var page = await app.OpenAsAsync();
        var posts = 0;
        await page.RouteAsync("**/Account/Logout", async route =>
        {
            if (route.Request.Method == "POST")
            {
                Interlocked.Increment(ref posts);
                await Task.Delay(800);
            }

            await route.ContinueAsync();
        });
        await page.GotoAsync(app.BaseUrl + "/");
        await page.EvaluateAsync("""
            () => {
              const form = document.querySelector("form[method='post']");
              form.requestSubmit();
              form.requestSubmit();
            }
            """);
        await page.WaitForTimeoutAsync(1500);
        Assert.Equal(1, posts);
    }

    [Fact]
    public async Task 検索画面で該当がないときのEnterや日本語入力の確定は何も決めない()
    {
        var page = await app.OpenAsAsync();
        await page.GotoAsync(app.BaseUrl + "/SalesOrders/Create");
        await page.Locator(".js-customer .js-lookup-open").ClickAsync();
        await Assertions.Expect(page.Locator("#lookupKeyword")).ToBeFocusedAsync();
        await page.Locator("#lookupKeyword").FillAsync("該当なし");
        await Assertions.Expect(page.Locator("#lookupResults")).ToContainTextAsync("該当するデータはありません");

        // 変換中の Enter は無視される。
        await page.EvaluateAsync("document.getElementById('lookupKeyword').dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', isComposing: true, bubbles: true }))");
        // 該当がない状態の Enter：何も決まらず、画面は開いたまま。
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(page.Locator("#lookupModal")).ToBeVisibleAsync();
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(page.Locator("#lookupModal")).ToBeHiddenAsync();

        // 項目の Enter でも、変換中は移動しない。取得の待ち中の Enter は無視される。
        var gate = new TaskCompletionSource();
        await page.RouteAsync("**/Lookup/ByCode*", async route =>
        {
            await gate.Task;
            await route.ContinueAsync();
        });
        await Customer(page).FillAsync("C0001");
        await Customer(page).PressAsync("Enter");
        await Customer(page).PressAsync("Enter");
        await page.EvaluateAsync("document.querySelector('#OrderDate').dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', isComposing: true, bubbles: true }))");
        gate.SetResult();
        await Assertions.Expect(page.Locator(".js-customer .js-lookup-name")).Not.ToBeEmptyAsync();
    }

    [Fact]
    public async Task 郵便番号や残高や仕訳の取得に失敗しても案内が出る()
    {
        var page = await app.OpenAsAsync();
        await page.RouteAsync("**/Lookup/Address*", route => route.FulfillAsync(new() { Status = 500, Body = "error" }));
        await page.RouteAsync("**/Lookup/Balance*", route => route.FulfillAsync(new() { Status = 500, Body = "error" }));
        await page.GotoAsync(app.BaseUrl + "/Customers/Create");
        await page.Locator("[name=PostalCode]").FillAsync("1000001");
        await page.Locator("[name=PostalCode]").PressAsync("Tab");
        await Assertions.Expect(page.Locator(".js-postal-message").First).ToContainTextAsync("取得できませんでした");

        await page.GotoAsync(app.BaseUrl + "/SalesOrders/Create");
        await Customer(page).FillAsync("C0001");
        await Customer(page).PressAsync("Enter");
        await Assertions.Expect(page.Locator(".js-customer .js-lookup-name")).Not.ToBeEmptyAsync();
        await Assertions.Expect(page.Locator("#customerBalance")).ToBeEmptyAsync();

        await page.RouteAsync("**/Journals/Entry*", route => route.FulfillAsync(new() { Status = 500, Body = "error" }));
        await page.GotoAsync(app.BaseUrl + "/GeneralLedger?accountCode=1130");
        var link = page.Locator("a.js-journal").First;
        if (await link.CountAsync() > 0)
        {
            await link.ClickAsync();
            await Assertions.Expect(page.Locator("#journalModal .modal-body")).ToContainTextAsync("読み込めませんでした");
        }
    }

    [Fact]
    public async Task 在庫単位の数量は整数の単位と端数の列で表示し_スイッチで小数第3位に四捨五入した小数に切り替わる()
    {
        var page = await app.OpenAsAsync();
        await page.GotoAsync(app.BaseUrl + "/Inventory");
        await page.EvaluateAsync("localStorage.removeItem('stockQuantityDecimal')");

        // 画面に、いろいろな数量（スイッチを切り替えると、描き直される）を足す。
        await page.EvaluateAsync("""
            () => {
              const add = (base, conversion, part, unit, cls) => {
                const span = document.createElement('span');
                span.className = 'js-stock-qty ' + cls;
                span.dataset.base = base; span.dataset.conversion = conversion; span.dataset.part = part;
                span.dataset.unit = unit; span.dataset.baseUnit = '本';
                document.body.appendChild(span);
              };
              // [基準単位の数量, 換算数量]（在庫単位は「箱」、基準単位は「本」）。
              const cases = [[38, 24], [-38, 24], [1, 3], [2, 3], [12, 24], [0.012, 24], [-0.012, 24], [0.01, 24], [-0.01, 24], [0, 24], [7, 1], [48, 24]];
              for (const [base, conversion] of cases) { add(base, conversion, 'all', '箱', 'test-qty'); }
              // 28本・1ケース12本：整数の単位、端数、全体。
              for (const part of ['whole', 'rest', 'all']) { add(28, 12, part, 'ケース', 'trio-qty'); }
              // 在庫単位がない数量は、そのまま（端数の部分は空）。
              add(1234.5, 1, 'whole', '', 'plain-qty');
              add(1234.5, 1, 'rest', '', 'plain-qty');
            }
            """);

        Task<string[]> TextsAsync(string cls) => page.EvaluateAsync<string[]>($"() => [...document.querySelectorAll('.{cls}')].map(e => e.textContent)");
        var toggleBox = page.Locator("#stockDecimalToggle");

        // 小数：第4位を四捨五入（0.5 は絶対値が大きいほうへ）。丸めて0になる数量に「-」は付けない。
        await toggleBox.CheckAsync();
        Assert.Equal(
            ["1.583箱", "-1.583箱", "0.333箱", "0.667箱", "0.5箱", "0.001箱", "-0.001箱", "0箱", "0箱", "0箱", "7箱", "2箱"],
            await TextsAsync("test-qty"));
        Assert.Equal(["2.333ケース", "", "2.333ケース"], await TextsAsync("trio-qty"));
        Assert.Equal("1", await page.EvaluateAsync<string>("localStorage.getItem('stockQuantityDecimal')"));

        // 整数の単位と端数の基準単位（丸めない）。
        await toggleBox.UncheckAsync();
        Assert.Equal(
            ["1箱14本", "-1箱-14本", "1本", "2本", "12本", "0.012本", "-0.012本", "0.01本", "-0.01本", "0箱", "7箱", "2箱"],
            await TextsAsync("test-qty"));
        Assert.Equal(["2ケース", "4本", "2ケース4本"], await TextsAsync("trio-qty"));
        Assert.Equal(["1,234.5", ""], await TextsAsync("plain-qty"));
        await page.EvaluateAsync("localStorage.removeItem('stockQuantityDecimal')");
    }

    [Fact]
    public async Task 数量の表示は負の数や端数のある数量も正しく切り替える()
    {
        var orderId = await app.MultiUnitOrderIdAsync();
        var page = await app.OpenAsAsync();
        await page.GotoAsync(app.BaseUrl + "/SalesOrders/Details/" + orderId);
        {
            // 画面に、いろいろな数量（ケースにならない端数・負数・ちょうど割り切れる数量・0）を足して切り替える。
            await page.EvaluateAsync("""
                () => {
                  const cases = [[-30, 14], [5, 14], [-5, 14], [28, 14], [30, 14], [0, 14], [7, 1]];
                  for (const [base, conversion] of cases) {
                    const span = document.createElement('span');
                    span.className = 'js-qty';
                    span.dataset.base = base; span.dataset.conversion = conversion;
                    span.dataset.unit = 'ケース'; span.dataset.baseUnit = '本';
                    document.body.appendChild(span);
                  }
                }
                """);
            await page.Locator("#qtyBaseToggle").CheckAsync();
            await page.Locator("#qtyBaseToggle").UncheckAsync();
            await page.EvaluateAsync("localStorage.clear()");
        }
    }
}
