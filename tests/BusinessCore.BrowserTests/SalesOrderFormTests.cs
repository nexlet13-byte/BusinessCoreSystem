using Microsoft.Playwright;

namespace BusinessCore.BrowserTests;

/// <summary>受注の入力画面（コード入力・虫眼鏡・行の追加削除・単位・合計のプレビュー・Enter 移動）を、実際のブラウザで操作する。</summary>
[Collection("Browser")]
public sealed class SalesOrderFormTests(BrowserAppFixture app)
{
    private static ILocator Customer(IPage page) => page.Locator(".js-customer .js-lookup-code");

    private static ILocator Row(IPage page, int index) => page.Locator("#orderLines tbody tr").Nth(index);

    [Fact]
    public async Task 受注を入力して登録できる()
    {
        var page = await app.OpenAsAsync();
        await page.GotoAsync(app.BaseUrl + "/SalesOrders/Create");

        // 得意先：コードを打って Enter。名称が出る。
        await Customer(page).FillAsync("c0001");
        await Customer(page).PressAsync("Enter");
        await Assertions.Expect(page.Locator(".js-customer .js-lookup-name")).ToContainTextAsync("みなと食品");

        // 納入先：得意先を決めてから選ぶ。名称・住所が入る。
        await page.Locator(".js-destination .js-lookup-code").FillAsync("D01");
        await page.Locator(".js-destination .js-lookup-code").PressAsync("Enter");
        await Assertions.Expect(page.Locator("#DeliveryName")).Not.ToHaveValueAsync("");

        // 1行目：商品（複数の単位をもつ緑茶）を選び、単位をケースに替える。
        var row = Row(page, 0);
        await row.Locator(".js-lookup-code").FillAsync("P-1002");
        await row.Locator(".js-lookup-code").PressAsync("Enter");
        await Assertions.Expect(row.Locator(".js-tax")).Not.ToBeEmptyAsync();
        await row.Locator("input[name$='.Quantity']").FillAsync("2");
        await row.Locator(".js-unit-select").SelectOptionAsync(new SelectOptionValue { Label = "ケース" });
        await Assertions.Expect(row.Locator(".js-conversion")).Not.ToHaveValueAsync("");
        await row.Locator(".js-conversion").FillAsync("6");

        // 2行目を追加して、区分をサンプル・値引き・金額調整に替えてみる。
        await page.Locator("#addLine").ClickAsync();
        var second = Row(page, 1);
        await second.Locator(".js-category-code").FillAsync("03");
        await second.Locator(".js-category-code").PressAsync("Tab");
        await second.Locator(".js-category-code").FillAsync("02");
        await second.Locator(".js-category-code").PressAsync("Tab");
        await second.Locator("input[name$='.ProductName']").FillAsync("特別値引き");
        await second.Locator("input[name$='.UnitPrice']").FillAsync("-100");
        await second.Locator("input[name$='.UnitPrice']").PressAsync("Tab");
        await second.Locator(".js-category").SelectOptionAsync(new SelectOptionValue { Label = "受注" });

        // 3行目は商品を選んでから消す。
        await page.Locator("#addLine").ClickAsync();
        await Row(page, 2).Locator(".js-remove-line").ClickAsync();
        await Assertions.Expect(page.Locator("#orderLines tbody tr")).ToHaveCountAsync(2);

        // 2行目の商品。コードを間違えて直す。
        await second.Locator(".js-lookup-code").FillAsync("zzz");
        await second.Locator(".js-lookup-code").PressAsync("Tab");
        await Assertions.Expect(second.Locator(".js-lookup-message")).ToContainTextAsync("該当するコードがありません");
        await second.Locator(".js-lookup-code").FillAsync("P-2001");
        await second.Locator(".js-lookup-code").PressAsync("Tab");
        await second.Locator("input[name$='.Quantity']").FillAsync("3");

        // 合計のプレビューが出る（サーバーの計算結果）。
        await Assertions.Expect(page.Locator("#totals")).ToContainTextAsync("合計");

        await page.Locator("#salesOrderForm button[type=submit]").ClickAsync();
        await page.WaitForURLAsync(url => url.Contains("/SalesOrders/Details/", StringComparison.Ordinal));
        var orderId = page.Url[(page.Url.LastIndexOf('/') + 1)..];

        // 単位が違う明細があるので、数量の表示を基準単位に切り替えられる（選んだ表示は覚えている）。
        var toggle = page.Locator("#qtyBaseToggle");
        await QuantityToggle.SetAsync(page, true);
        await page.ReloadAsync();
        await Assertions.Expect(toggle).ToBeCheckedAsync();
        await QuantityToggle.SetAsync(page, false);

        // 出荷の入力画面：出荷数量・出荷日・単位を変えると、合計を計算し直す。
        await page.GotoAsync(app.BaseUrl + "/SalesSlips/Create?orderId=" + orderId);
        await page.Locator(".js-delivery-date").FillAsync("2031-03-01");
        await page.Locator(".js-shipment-date").FillAsync("2031-03-10");
        await page.Locator(".js-shipment-date").PressAsync("Tab");
        await Assertions.Expect(page.Locator(".js-delivery-date")).ToHaveValueAsync("2031-03-10");
        var shipUnit = page.Locator(".js-ship-unit").First;
        var shipQuantity = page.Locator("input[name$='.Quantity']").First;
        await shipQuantity.FillAsync("1");
        await shipUnit.SelectOptionAsync(new SelectOptionValue { Index = 1 });
        await shipUnit.SelectOptionAsync(new SelectOptionValue { Index = 0 });
        await shipQuantity.FillAsync("0.333");
        await shipUnit.SelectOptionAsync(new SelectOptionValue { Index = 1 });
        await Assertions.Expect(page.Locator("#totals")).ToContainTextAsync("合計");
    }
}
