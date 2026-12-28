using Microsoft.Playwright;

namespace BusinessCore.BrowserTests;

/// <summary>受注の入力画面（コード入力・虫眼鏡・行の追加削除・単位・合計のプレビュー・Enter 移動）を、実際のブラウザで操作する。</summary>
[Collection("Browser")]
public sealed class SalesOrderFormTests(BrowserAppFixture app)
{
    private static ILocator Customer(IPage page) => page.Locator(".js-customer .js-lookup-code");

    /// <summary>金額の欄は、フォーカスするとカンマを外すので、フォーカスしてから全選択して打ち、Tab で確定する（Fill だと、カンマを外す前の選択が崩れて、値が足されることがある）。</summary>
    private static async Task TypePriceAsync(ILocator price, string value)
    {
        await price.FocusAsync();
        await price.SelectTextAsync();
        await price.PressSequentiallyAsync(value);
        await price.PressAsync("Tab");
    }

    private static ILocator Row(IPage page, int index) => page.Locator("#orderLines tbody tr").Nth(index);

    [Fact]
    public async Task 商品を選ぶと_主要単位があればその単位が最初に選ばれ_なければ基準単位になる()
    {
        var code = await app.PrimaryCaseProductCodeAsync();
        var page = await app.OpenAsAsync();
        await page.GotoAsync(app.BaseUrl + "/SalesOrders/Create");

        // 主要単位がケースの商品は、最初からケースが選ばれ、換算数量（12）も入る。選択肢の並びは基準単位が先頭のまま。
        var row = Row(page, 0);
        await row.Locator(".js-lookup-code").FillAsync(code);
        await row.Locator(".js-lookup-code").PressAsync("Enter");
        await Assertions.Expect(row.Locator(".js-tax")).Not.ToBeEmptyAsync();
        await Assertions.Expect(row.Locator(".js-unit-select")).ToHaveValueAsync("ケース");
        await Assertions.Expect(row.Locator(".js-conversion")).ToHaveValueAsync("12");
        await Assertions.Expect(row.Locator(".js-unit-select option").First).ToHaveTextAsync("箱");

        // 主要単位を決めていない商品は、基準単位。
        await page.Locator("#addLine").ClickAsync();
        var second = Row(page, 1);
        await second.Locator(".js-lookup-code").FillAsync("P-1002");
        await second.Locator(".js-lookup-code").PressAsync("Enter");
        await Assertions.Expect(second.Locator(".js-tax")).Not.ToBeEmptyAsync();
        await Assertions.Expect(second.Locator(".js-unit-select")).ToHaveValueAsync("箱");
    }

    [Fact]
    public async Task 輸出免税の得意先を選ぶと取引にチェックが入り商品の税の表示と合計が免税になる()
    {
        var code = await app.ExportCustomerCodeAsync();
        var page = await app.OpenAsAsync();
        await page.GotoAsync(app.BaseUrl + "/SalesOrders/Create");
        var check = page.Locator(".js-export-trade");
        await Assertions.Expect(check).Not.ToBeCheckedAsync();

        // 国内の得意先：商品の税率が出る。
        await Customer(page).FillAsync("c0001");
        await Customer(page).PressAsync("Enter");
        await Assertions.Expect(page.Locator(".js-customer .js-lookup-name")).ToContainTextAsync("みなと食品");
        var row = Row(page, 0);
        await row.Locator(".js-lookup-code").FillAsync("P-1002");
        await row.Locator(".js-lookup-code").PressAsync("Enter");
        await row.Locator("input[name$='.Quantity']").FillAsync("1");
        await Assertions.Expect(row.Locator(".js-tax")).ToContainTextAsync("8%");
        await Assertions.Expect(page.Locator("#totals")).ToContainTextAsync("8%（軽減） 対象");

        // 輸出免税の得意先に替える：チェックが入り、商品の税の表示と合計が「免税」になる。
        await Customer(page).FillAsync(code);
        await Customer(page).PressAsync("Enter");
        await Assertions.Expect(page.Locator(".js-customer .js-lookup-name")).ToContainTextAsync("海外商事");
        await Assertions.Expect(check).ToBeCheckedAsync();
        await Assertions.Expect(row.Locator(".js-tax")).ToHaveTextAsync("免税");
        await Assertions.Expect(page.Locator("#totals")).ToContainTextAsync("免税 金額");

        // 手でチェックを外すと、国内の取引に戻る。
        await check.UncheckAsync();
        await Assertions.Expect(row.Locator(".js-tax")).ToContainTextAsync("8%");
        await Assertions.Expect(page.Locator("#totals")).ToContainTextAsync("8%（軽減） 対象");

        // 品名を入力する行を足すと、取引に合わせた税区分が初期値になる。
        await check.CheckAsync();
        await page.Locator("#addLine").ClickAsync();
        var free = Row(page, 1);
        await free.Locator(".js-category-code").FillAsync("02");
        await free.Locator(".js-category-code").PressAsync("Tab");
        await Assertions.Expect(free.Locator("select[name$='.TaxCategory']")).ToHaveValueAsync("3");
        await check.UncheckAsync();
        await Assertions.Expect(free.Locator("select[name$='.TaxCategory']")).ToHaveValueAsync("1");
    }

    [Fact]
    public async Task 税込単価の商品を選ぶと税込チェックが入り_輸出免税の取引では無効になり単価が税抜に換算される()
    {
        var product = await app.InclusiveProductCodeAsync();
        var exportCode = await app.ExportCustomerCodeAsync();
        var page = await app.OpenAsAsync();
        await page.GotoAsync(app.BaseUrl + "/SalesOrders/Create");
        await Customer(page).FillAsync("c0001");
        await Customer(page).PressAsync("Enter");
        await Assertions.Expect(page.Locator(".js-customer .js-lookup-name")).ToContainTextAsync("みなと食品");
        var row = Row(page, 0);
        var box = row.Locator(".js-inclusive");
        var price = row.Locator("input[name$='.UnitPrice']");

        // 商品を選ぶ前は、チェックできない。選ぶと、商品の設定（税込）が入り、単価は商品のまま。合計は税込から税を引いた額になる。
        await Assertions.Expect(box).ToBeDisabledAsync();
        await row.Locator(".js-lookup-code").FillAsync(product);
        await row.Locator(".js-lookup-code").PressAsync("Enter");
        await row.Locator("input[name$='.Quantity']").FillAsync("1");
        await Assertions.Expect(box).ToBeCheckedAsync();
        await Assertions.Expect(price).ToHaveValueAsync("1,100");
        await Assertions.Expect(page.Locator("#totals [data-total='excluding']")).ToHaveTextAsync("1,000 円");
        await Assertions.Expect(page.Locator("#totals [data-total='including']")).ToHaveTextAsync("1,100 円");

        // 輸出免税の得意先に替える：チェックは外れて無効になり、単価は税抜（1,100 ÷ 1.1 ＝ 1,000）に換算される。
        await Customer(page).FillAsync(exportCode);
        await Customer(page).PressAsync("Enter");
        await Assertions.Expect(page.Locator(".js-export-trade")).ToBeCheckedAsync();
        await Assertions.Expect(box).ToBeDisabledAsync();
        await Assertions.Expect(box).Not.ToBeCheckedAsync();
        await Assertions.Expect(price).ToHaveValueAsync("1,000");

        // 国内の得意先に戻すと、チェックと単価が元に戻る。
        await Customer(page).FillAsync("c0001");
        await Customer(page).PressAsync("Enter");
        await Assertions.Expect(page.Locator(".js-export-trade")).Not.ToBeCheckedAsync();
        await Assertions.Expect(box).ToBeEnabledAsync();
        await Assertions.Expect(box).ToBeCheckedAsync();
        await Assertions.Expect(price).ToHaveValueAsync("1,100");

        // チェックを外すと税抜の単価として扱い、合計が計算し直される（税抜 1,100 円、税込 1,210 円）。
        await box.UncheckAsync();
        await Assertions.Expect(page.Locator("#totals [data-total='excluding']")).ToHaveTextAsync("1,100 円");
        await Assertions.Expect(page.Locator("#totals [data-total='including']")).ToHaveTextAsync("1,210 円");
    }

    [Fact]
    public async Task 輸出免税の換算は_打ち直した単価を守り_軽減税率と受注日の税率で行う()
    {
        var product = await app.InclusiveProductCodeAsync();
        var reduced = await app.InclusiveReducedProductCodeAsync();
        var exportCode = await app.ExportCustomerCodeAsync();
        var page = await app.OpenAsAsync();
        await page.GotoAsync(app.BaseUrl + "/SalesOrders/Create");
        await Customer(page).FillAsync("c0001");
        await Customer(page).PressAsync("Enter");
        await Assertions.Expect(page.Locator(".js-customer .js-lookup-name")).ToContainTextAsync("みなと食品");
        var row = Row(page, 0);
        var box = row.Locator(".js-inclusive");
        var price = row.Locator("input[name$='.UnitPrice']");
        var export = page.Locator(".js-export-trade");

        // 税込単価を打ち直しても、輸出免税の取引にすると、その単価を税抜に換算する。戻すと、打ち直した値に戻る。
        await row.Locator(".js-lookup-code").FillAsync(product);
        await row.Locator(".js-lookup-code").PressAsync("Enter");
        await row.Locator("input[name$='.Quantity']").FillAsync("1");
        await Assertions.Expect(price).ToHaveValueAsync("1,100");
        await TypePriceAsync(price, "1200");
        await export.CheckAsync();
        await Assertions.Expect(price).ToHaveValueAsync("1,090.909");
        await export.UncheckAsync();
        await Assertions.Expect(price).ToHaveValueAsync("1,200");
        await Assertions.Expect(box).ToBeCheckedAsync();

        // 免税の間に単価を打ち直したら、その単価は税抜として扱う（戻しても、税込に戻さない）。
        await export.CheckAsync();
        await TypePriceAsync(price, "900");
        await export.UncheckAsync();
        await Assertions.Expect(price).ToHaveValueAsync("900");
        await Assertions.Expect(box).Not.ToBeCheckedAsync();

        // 軽減税率の商品は、÷1.08 で換算する（1,080 → 1,000）。
        await row.Locator(".js-lookup-code").FillAsync(reduced);
        await row.Locator(".js-lookup-code").PressAsync("Enter");
        await Assertions.Expect(price).ToHaveValueAsync("1,080");
        await Assertions.Expect(box).ToBeCheckedAsync();
        await export.CheckAsync();
        await Assertions.Expect(price).ToHaveValueAsync("1,000");
        await export.UncheckAsync();

        // 受注日の税率で換算する：2019年9月30日は標準税率8%（1,100 ÷ 1.08）、10月1日は10%。
        await row.Locator(".js-lookup-code").FillAsync(product);
        await row.Locator(".js-lookup-code").PressAsync("Enter");
        await Assertions.Expect(price).ToHaveValueAsync("1,100");
        await page.Locator(".js-order-date").FillAsync("2019-09-30");
        await Customer(page).FillAsync(exportCode);
        await Customer(page).PressAsync("Enter");
        await Assertions.Expect(export).ToBeCheckedAsync();
        await Assertions.Expect(price).ToHaveValueAsync("1,018.519");
        await page.Locator(".js-order-date").FillAsync("2019-10-01");
        await Assertions.Expect(price).ToHaveValueAsync("1,000");
    }

    [Fact]
    public async Task 商品の行を品名の行に替えると税込は外れ_行を足しても商品の行の税込は残る()
    {
        var product = await app.InclusiveProductCodeAsync();
        var page = await app.OpenAsAsync();
        await page.GotoAsync(app.BaseUrl + "/SalesOrders/Create");
        var row = Row(page, 0);
        var box = row.Locator(".js-inclusive");
        await row.Locator(".js-lookup-code").FillAsync(product);
        await row.Locator(".js-lookup-code").PressAsync("Enter");
        await Assertions.Expect(box).ToBeCheckedAsync();

        // 行を足しても、1行目のチェックは残り、名前の添字は変わらない。
        await page.Locator("#addLine").ClickAsync();
        await Assertions.Expect(box).ToBeCheckedAsync();
        await Assertions.Expect(box).ToHaveAttributeAsync("name", "Lines[0].IsTaxInclusive");
        await Assertions.Expect(Row(page, 1).Locator(".js-inclusive")).ToHaveAttributeAsync("name", "Lines[1].IsTaxInclusive");

        // 区分を送料（品名の行）に替えると、前の商品の「税込」は引き継がない（初期値は税抜）。
        await row.Locator(".js-category-code").FillAsync("02");
        await row.Locator(".js-category-code").PressAsync("Tab");
        await Assertions.Expect(box).ToBeEnabledAsync();
        await Assertions.Expect(box).Not.ToBeCheckedAsync();
    }

    [Fact]
    public async Task 品名を入力する行は税区分が標準か軽減のときだけ税込にでき_消費税調整の行はできない()
    {
        var page = await app.OpenAsAsync();
        await page.GotoAsync(app.BaseUrl + "/SalesOrders/Create");
        await page.Locator("#addLine").ClickAsync();
        var free = Row(page, 1);
        await free.Locator(".js-category-code").FillAsync("02");
        await free.Locator(".js-category-code").PressAsync("Tab");
        var box = free.Locator(".js-inclusive");

        // 税区分が標準：税込にできる。非課税を選ぶとチェックが外れて無効になり、標準に戻すと元の値に戻る。
        await Assertions.Expect(box).ToBeEnabledAsync();
        await box.CheckAsync();
        await free.Locator("select[name$='.TaxCategory']").SelectOptionAsync("9");
        await Assertions.Expect(box).ToBeDisabledAsync();
        await Assertions.Expect(box).Not.ToBeCheckedAsync();
        await free.Locator("select[name$='.TaxCategory']").SelectOptionAsync("1");
        await Assertions.Expect(box).ToBeEnabledAsync();
        await Assertions.Expect(box).ToBeCheckedAsync();
    }

    [Fact]
    public async Task 消費税調整の行は税込にできない()
    {
        var page = await app.OpenAsAsync();
        await page.GotoAsync(app.BaseUrl + "/SalesSlips/Direct");
        var row = Row(page, 0);
        var box = row.Locator(".js-inclusive");
        await row.Locator(".js-category-code").FillAsync("08");
        await row.Locator(".js-category-code").PressAsync("Tab");
        await Assertions.Expect(box).ToBeEnabledAsync();
        await row.Locator(".js-category-code").FillAsync("09");
        await row.Locator(".js-category-code").PressAsync("Tab");
        await Assertions.Expect(box).ToBeDisabledAsync();
    }

    [Fact]
    public async Task 取引を切り替えても利用者が選んだ税区分と消費税調整の行は変わらない()
    {
        var code = await app.ExportCustomerCodeAsync();
        var page = await app.OpenAsAsync();
        await page.GotoAsync(app.BaseUrl + "/SalesSlips/Direct");
        var check = page.Locator(".js-export-trade");

        // 区分のコード 07（諸口）は品名を入力する行。1行目は、利用者が軽減を選ぶ（取引を切り替えても、変えない）。
        var first = Row(page, 0);
        await first.Locator(".js-category-code").FillAsync("07");
        await first.Locator(".js-category-code").PressAsync("Tab");
        var firstTax = first.Locator("select[name$='.TaxCategory']");
        await firstTax.SelectOptionAsync("2");

        // 2行目は、選ばずに初期値のまま。取引に合わせて動く（軽減に戻らず、標準に戻る）。
        await page.Locator("#addLine").ClickAsync();
        var second = Row(page, 1);
        await second.Locator(".js-category-code").FillAsync("07");
        await second.Locator(".js-category-code").PressAsync("Tab");
        var secondTax = second.Locator("select[name$='.TaxCategory']");
        await check.CheckAsync();
        await Assertions.Expect(secondTax).ToHaveValueAsync("3");
        await Assertions.Expect(firstTax).ToHaveValueAsync("2");
        await check.UncheckAsync();
        await Assertions.Expect(secondTax).ToHaveValueAsync("1");
        await Assertions.Expect(firstTax).ToHaveValueAsync("2");

        // 得意先を輸出免税の得意先に替えても、選んだ軽減は変わらない。
        await Customer(page).FillAsync(code);
        await Customer(page).PressAsync("Enter");
        await Assertions.Expect(check).ToBeCheckedAsync();
        await Assertions.Expect(firstTax).ToHaveValueAsync("2");
        await Assertions.Expect(secondTax).ToHaveValueAsync("3");

        // 消費税調整の行（区分 09）は、輸出免税を選べないので、初期値も輸出免税にしない。
        await page.Locator("#addLine").ClickAsync();
        var third = Row(page, 2);
        await third.Locator(".js-category-code").FillAsync("09");
        await third.Locator(".js-category-code").PressAsync("Tab");
        await Assertions.Expect(third.Locator("select[name$='.TaxCategory']")).Not.ToHaveValueAsync("3");
    }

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
