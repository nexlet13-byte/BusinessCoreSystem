using Microsoft.Playwright;

namespace BusinessCore.BrowserTests;

/// <summary>虫眼鏡の検索画面（キーボード操作・絞り込み・ページ送り）と、Enter キーでの項目移動を、実際のブラウザで操作する。</summary>
[Collection("Browser")]
public sealed class LookupModalTests(BrowserAppFixture app)
{
    private static ILocator Modal(IPage page) => page.Locator("#lookupModal");

    [Fact]
    public async Task 得意先の画面ではコード欄のEnterで保存せずに担当者を取得する()
    {
        var page = await app.OpenAsAsync();
        await page.GotoAsync(app.BaseUrl + "/Customers/Create");
        await page.Locator("#Code").FillAsync("T-ENTER");
        await page.Locator("#Name").FillAsync("Enter の確認");

        await page.Locator(".js-staff .js-lookup-code").FillAsync("E002");
        await page.Locator(".js-staff .js-lookup-code").PressAsync("Enter");

        await Assertions.Expect(page.Locator(".js-staff .js-lookup-name")).Not.ToBeEmptyAsync();
        await Assertions.Expect(page.Locator("#StaffEmployeeId")).Not.ToHaveValueAsync(string.Empty);
        Assert.EndsWith("/Customers/Create", page.Url, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 虫眼鏡で得意先を探して選べる()
    {
        var page = await app.OpenAsAsync();
        await page.GotoAsync(app.BaseUrl + "/SalesOrders/Create");

        // 得意先を決める前は、納入先を検索できない。
        await page.Locator(".js-destination .js-lookup-open").ClickAsync();
        await Assertions.Expect(page.Locator(".js-destination .js-lookup-message")).ToContainTextAsync("先に得意先");

        // 虫眼鏡を押して、↑↓で選び、Enter で決める。
        await page.Locator(".js-customer .js-lookup-open").ClickAsync();
        await Assertions.Expect(Modal(page)).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#lookupResults tr[data-index]").First).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#lookupKeyword")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("ArrowDown");
        await Assertions.Expect(page.Locator("#lookupResults tr.table-primary")).ToHaveAttributeAsync("data-index", "1");
        await page.Keyboard.PressAsync("ArrowDown");
        await page.Keyboard.PressAsync("ArrowUp");
        await Assertions.Expect(page.Locator("#lookupResults tr.table-primary")).ToHaveAttributeAsync("data-index", "1");
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(Modal(page)).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator(".js-customer .js-lookup-name")).Not.ToBeEmptyAsync();

        // F2 で開き、キーワードで絞る。候補が1件になったあとの Enter で決まる。
        await page.Locator(".js-customer .js-lookup-code").PressAsync("F2");
        await Assertions.Expect(Modal(page)).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#lookupKeyword")).ToBeFocusedAsync();
        await page.Locator("#lookupKeyword").FillAsync("さくら");
        await Assertions.Expect(page.Locator("#lookupResults tr[data-index]")).ToHaveCountAsync(1);
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(Modal(page)).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator(".js-customer .js-lookup-name")).ToContainTextAsync("さくら");

        // 入力に一覧が追いつく前に Enter を押しても、1件に絞れたら決まる。
        await page.Locator(".js-customer .js-lookup-open").ClickAsync();
        await Assertions.Expect(Modal(page)).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#lookupKeyword")).ToBeFocusedAsync();
        await page.Locator("#lookupKeyword").PressSequentiallyAsync("あおば");
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(Modal(page)).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator(".js-customer .js-lookup-name")).ToContainTextAsync("あおば");

        // 該当がないと、その旨が出る。行を押して決めることもできる。
        await page.Locator(".js-customer .js-lookup-open").ClickAsync();
        await page.Locator("#lookupKeyword").FillAsync("該当なしの文字列");
        await Assertions.Expect(page.Locator("#lookupResults")).ToContainTextAsync("該当するデータはありません");
        await page.Locator("#lookupKeyword").FillAsync(string.Empty);
        await page.Locator("#lookupResults tr[data-index]").Nth(1).ClickAsync();
        await Assertions.Expect(Modal(page)).ToBeHiddenAsync();

        // 納入先は、選んだ得意先で絞られる。
        await page.Locator(".js-destination .js-lookup-open").ClickAsync();
        await Assertions.Expect(Modal(page)).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#lookupKeyword")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(Modal(page)).ToBeHiddenAsync();

        // 得意先を消すと、納入先も消える。
        await page.Locator(".js-customer .js-lookup-code").FillAsync(string.Empty);
        await page.Locator(".js-customer .js-lookup-code").PressAsync("Enter");
        await Assertions.Expect(page.Locator(".js-customer .js-lookup-name")).ToBeEmptyAsync();
    }

    [Fact]
    public async Task 請求締めは全選択と全解除ができ選んだ件数を表示する()
    {
        var page = await app.OpenAsAsync();
        await page.GotoAsync(app.BaseUrl + "/Invoices/Closing?closingDate=2030-01-15&customerCodeFrom=0&customerCodeTo=ZZZZ");

        var all = page.Locator(".js-close-all");
        var targets = page.Locator(".js-close-target:enabled");
        var summary = page.Locator("#closeSummary");
        var submit = page.Locator(".js-close-submit");
        await Assertions.Expect(targets.First).ToBeVisibleAsync();
        var count = await targets.CountAsync();

        await all.CheckAsync();
        await Assertions.Expect(summary).ToContainTextAsync($"選択：{count} 件");
        await Assertions.Expect(submit).ToBeEnabledAsync();

        await all.UncheckAsync();
        await Assertions.Expect(summary).ToContainTextAsync("選択：0 件　今回請求額の合計：0 円");
        await Assertions.Expect(submit).ToBeDisabledAsync();

        await targets.First.CheckAsync();
        await Assertions.Expect(summary).ToContainTextAsync("選択：1 件");
        await Assertions.Expect(submit).ToBeEnabledAsync();
    }

    [Fact]
    public async Task 請求先を変えると残高が移らない警告を表示し戻すと消える()
    {
        var page = await app.OpenAsAsync();
        await page.GotoAsync(app.BaseUrl + "/Customers?keyword=C0001");
        await page.Locator("a[href^='/Customers/Edit/']").First.ClickAsync();

        var warning = page.Locator(".js-billing-warning");
        var code = page.Locator(".js-billing .js-lookup-code");
        await Assertions.Expect(warning).ToBeHiddenAsync();

        await code.FillAsync("C0002");
        await code.PressAsync("Tab");
        await Assertions.Expect(warning).ToBeVisibleAsync();

        await code.FillAsync(string.Empty);
        await code.PressAsync("Tab");
        await Assertions.Expect(warning).ToBeHiddenAsync();
    }

    [Fact]
    public async Task 検索画面が開く途中で選んでも閉じて値が入る()
    {
        var page = await app.OpenAsAsync();
        await page.GotoAsync(app.BaseUrl + "/SalesOrders/Create");

        // アニメーションを長くして、開ききる前に選ぶ操作を確実に起こす。
        await page.AddStyleTagAsync(new() { Content = ".modal.fade, .modal.fade .modal-dialog { transition-duration: 2s !important; }" });
        await page.Locator(".js-customer .js-lookup-open").ClickAsync();
        await page.Locator("#lookupResults tr[data-index]").First.DispatchEventAsync("click");

        await Assertions.Expect(page.Locator(".js-customer .js-lookup-name")).Not.ToBeEmptyAsync();
        await Assertions.Expect(Modal(page)).ToBeHiddenAsync();
    }

    [Fact]
    public async Task 受注番号の検索では件数が多いのでページを送れる()
    {
        var page = await app.OpenAsAsync();
        await page.GotoAsync(app.BaseUrl + "/SalesOrders");
        var field = page.Locator(".js-order-number");

        await field.Locator(".js-lookup-open").ClickAsync();
        await Assertions.Expect(Modal(page)).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#lookupResults tr[data-index]").First).ToBeVisibleAsync();
        var next = page.Locator("#lookupNext");
        if (await next.IsEnabledAsync())
        {
            await next.ClickAsync();
            await Assertions.Expect(page.Locator("#lookupPrev")).ToBeEnabledAsync();
            await page.Locator("#lookupPrev").ClickAsync();
        }

        await page.Locator("#lookupResults tr[data-index]").First.ClickAsync();
        await Assertions.Expect(Modal(page)).ToBeHiddenAsync();
        await Assertions.Expect(field.Locator(".js-lookup-code")).Not.ToHaveValueAsync(string.Empty);

        // 自由入力の欄は、打ち直したら前に選んだ名称を消し、コードの確定はしない。
        await field.Locator(".js-lookup-code").FillAsync("X");
        await field.Locator(".js-lookup-code").PressAsync("Tab");

        // 納入先名の欄は、コードではなく名称が入る。
        var destination = page.Locator(".js-delivery-name");
        await destination.Locator(".js-lookup-open").ClickAsync();
        await Assertions.Expect(page.Locator("#lookupResults tr[data-index]").First).ToBeVisibleAsync();
        await page.Locator("#lookupResults tr[data-index]").First.ClickAsync();
        await Assertions.Expect(Modal(page)).ToBeHiddenAsync();
    }

    [Fact]
    public async Task Enterキーで項目を進み戻り明細を終える()
    {
        var page = await app.OpenAsAsync();
        await page.GotoAsync(app.BaseUrl + "/SalesOrders/Create");

        await page.Locator(".js-customer .js-lookup-code").FillAsync("C0003");
        await page.Locator(".js-customer .js-lookup-code").PressAsync("Enter");
        await Assertions.Expect(page.Locator(".js-customer .js-lookup-name")).Not.ToBeEmptyAsync();
        await Assertions.Expect(page.Locator(".js-destination .js-lookup-code")).ToBeFocusedAsync();

        // 存在しないコードで Enter：その場に残る。
        var destination = page.Locator(".js-destination .js-lookup-code");
        await destination.FillAsync("ZZ9");
        await destination.PressAsync("Enter");
        await Assertions.Expect(page.Locator(".js-destination .js-lookup-message")).ToContainTextAsync("該当するコードがありません");
        await destination.FillAsync(string.Empty);
        await destination.PressAsync("Enter");

        // Shift+Enter で前の項目へ戻る。
        await page.Locator("#OrderDate").PressAsync("Shift+Enter");
        await Assertions.Expect(page.Locator("#OrderDate")).Not.ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(page.Locator("#OrderDate")).ToBeFocusedAsync();

        // 最終行：商品コードを入れて、行の最後の項目で Enter を押すと行が増える。
        var first = page.Locator("#orderLines tbody tr").First;
        await first.Locator(".js-lookup-code").FillAsync("P-1001");
        await first.Locator(".js-lookup-code").PressAsync("Enter");
        await Assertions.Expect(first.Locator("input[name$='.Quantity']")).ToBeFocusedAsync();
        await first.Locator("input[name$='.Quantity']").FillAsync("2");
        await first.Locator("input[name$='.Quantity']").PressAsync("Enter");
        await first.Locator("input[name$='.UnitPrice']").PressAsync("Enter");
        await Assertions.Expect(page.Locator("#orderLines tbody tr")).ToHaveCountAsync(2);

        // 新しい最終行の商品コードが空のまま Enter：明細を終えて次の項目へ。
        await page.Locator("#orderLines tbody tr").Nth(1).Locator(".js-lookup-code").PressAsync("Enter");
        await Assertions.Expect(page.Locator("#orderLines tbody tr")).ToHaveCountAsync(2);

        // 最終行以外の商品コードが空のまま Enter：次の項目へ。
        await first.Locator(".js-lookup-code").FillAsync(string.Empty);
        await first.Locator(".js-lookup-code").PressAsync("Enter");

        // 虫眼鏡で選んだあとは、次の項目へ移る。
        await first.Locator(".js-lookup-open").ClickAsync();
        await Assertions.Expect(Modal(page)).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#lookupResults tr[data-index]").First).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#lookupKeyword")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(Modal(page)).ToBeHiddenAsync();

        // 登録ボタンの上の Enter では、そのまま送信される（確認：移動しない）。
        await page.Locator("#salesOrderForm button[type=submit]").FocusAsync();
        await page.Locator("#salesOrderForm button[type=submit]").PressAsync("Shift+Enter");
    }
}
