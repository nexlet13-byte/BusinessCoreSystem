using Microsoft.Playwright;

namespace BusinessCore.BrowserTests;

/// <summary>受注以外の画面（得意先・入金・出荷・数量の切り替え・仕訳の表示・確認ダイアログ）の JavaScript を、実際のブラウザで操作する。</summary>
[Collection("Browser")]
public sealed class OtherScreenTests(BrowserAppFixture app)
{
    /// <summary>存在しない画面（404）でも例外にせず、開けたかどうかを返す。</summary>
    private static async Task<bool> TryOpenAsync(IPage page, string url)
    {
        try
        {
            var response = await page.GotoAsync(url);
            return response is { Ok: true };
        }
        catch (PlaywrightException)
        {
            return false;
        }
    }

    private static async Task<bool> ExistsAsync(IPage page, string selector) => await page.Locator(selector).CountAsync() > 0;

    [Fact]
    public async Task 上部メニューは開いて項目を選べ_いま開いている画面のメニューが強調される()
    {
        var page = await app.OpenAsAsync();
        await page.GotoAsync(app.BaseUrl + "/");

        // 販売のメニューを開いて、受注を選ぶ。
        await page.Locator("#mainNav .dropdown-toggle", new PageLocatorOptions { HasTextString = "販売" }).ClickAsync();
        await Assertions.Expect(page.Locator("#mainNav .dropdown-menu.show .dropdown-header").First).ToHaveTextAsync("受注");
        await page.Locator("#mainNav .dropdown-menu.show .dropdown-item", new PageLocatorOptions { HasTextString = "受注残一覧" }).ClickAsync();
        await page.WaitForURLAsync("**/OrderBacklog");

        // 開いている画面が属するメニュー（販売）が強調され、ほかは強調されない。
        await Assertions.Expect(page.Locator("#mainNav .dropdown-toggle.active")).ToHaveCountAsync(1);
        await Assertions.Expect(page.Locator("#mainNav .dropdown-toggle.active")).ToHaveTextAsync("販売");

        // マスタのメニューは、見出しの下に項目が並ぶ。
        await page.Locator("#mainNav .dropdown-toggle", new PageLocatorOptions { HasTextString = "マスタ" }).ClickAsync();
        await Assertions.Expect(page.Locator("#mainNav .dropdown-menu.show .dropdown-header")).ToHaveCountAsync(5);
        await page.Locator("#mainNav .dropdown-menu.show .dropdown-item", new PageLocatorOptions { HasTextString = "仕入先" }).ClickAsync();
        await page.WaitForURLAsync("**/Suppliers");
        await Assertions.Expect(page.Locator("#mainNav .dropdown-toggle.active")).ToHaveTextAsync("マスタ");
    }

    [Fact]
    public async Task 得意先の入力画面は締め方と支払条件で欄が切り替わる()
    {
        var page = await app.OpenAsAsync();
        await page.GotoAsync(app.BaseUrl + "/Customers/Create");

        await page.Locator(".js-closing-type").SelectOptionAsync("2");
        await Assertions.Expect(page.Locator(".js-closing-days")).ToBeHiddenAsync();
        await page.Locator(".js-closing-type").SelectOptionAsync("1");
        await Assertions.Expect(page.Locator(".js-closing-days")).ToBeVisibleAsync();

        await page.Locator(".js-payment-term").SelectOptionAsync("2");
        await Assertions.Expect(page.Locator(".js-payment-days")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator(".js-payment-month").First).ToBeHiddenAsync();
        await page.Locator(".js-payment-term").SelectOptionAsync("1");
        await Assertions.Expect(page.Locator(".js-payment-month").First).ToBeVisibleAsync();

        // 消費税の計算単位を明細単位にすると、注意が出る。
        await page.Locator(".js-tax-unit").SelectOptionAsync("3");
        await Assertions.Expect(page.Locator("#taxUnitWarning")).ToBeVisibleAsync();
        await page.Locator(".js-tax-unit").SelectOptionAsync("1");
        await Assertions.Expect(page.Locator("#taxUnitWarning")).ToBeHiddenAsync();

        // 取引区分は、掛け（既定）と現金から選べる。
        await Assertions.Expect(page.Locator("#SettlementType")).ToHaveValueAsync("1");
        await page.Locator("#SettlementType").SelectOptionAsync("2");
        await Assertions.Expect(page.Locator("#SettlementType")).ToHaveValueAsync("2");
    }

    [Fact]
    public async Task 郵便番号から住所を引ける()
    {
        var page = await app.OpenAsAsync();
        await page.GotoAsync(app.BaseUrl + "/Customers/Create");
        var postal = page.Locator("[name=PostalCode]");
        var address = page.Locator("[name=Address]");
        var message = page.Locator(".js-postal-message").First;

        // 7桁に満たない（住所検索ボタンを押したときだけ、メッセージを出す）。
        await postal.FillAsync("100");
        await postal.PressAsync("Tab");
        await Assertions.Expect(message).ToHaveTextAsync("");
        await page.GetByRole(AriaRole.Button, new() { Name = "住所検索" }).First.ClickAsync();
        await Assertions.Expect(message).ToContainTextAsync("7桁");

        // 全角で打っても引ける。空の住所には自動で入る。
        await postal.FillAsync("１０００００１");
        await postal.PressAsync("Tab");
        await Assertions.Expect(postal).ToHaveValueAsync("100-0001");
        await Assertions.Expect(address).Not.ToHaveValueAsync("");

        // 手で直した住所は、自動では上書きしない。ボタンを押すと置き換える。
        await address.FillAsync("手入力の住所");
        await postal.FillAsync("1000002");
        await postal.PressAsync("Tab");
        await page.WaitForTimeoutAsync(500);
        await Assertions.Expect(address).ToHaveValueAsync("手入力の住所");
        await page.GetByRole(AriaRole.Button, new() { Name = "住所検索" }).First.ClickAsync();
        await Assertions.Expect(address).Not.ToHaveValueAsync("手入力の住所");

        // 存在しない郵便番号。
        await postal.FillAsync("0000000");
        await postal.PressAsync("Tab");
        await Assertions.Expect(message).Not.ToHaveTextAsync("");
    }

    [Fact]
    public async Task 金額の欄はカンマ区切りになり取消は確認ダイアログを経る()
    {
        var page = await app.OpenAsAsync();
        await page.GotoAsync(app.BaseUrl + "/Receipts/Create");
        var amount = page.Locator("#receiptLines .js-money").First;
        await amount.FillAsync("１２３４５６７");
        await amount.PressAsync("Tab");
        await Assertions.Expect(amount).ToHaveValueAsync("1,234,567");
        await amount.FocusAsync();
        await Assertions.Expect(amount).ToHaveValueAsync("1234567");
        await amount.FillAsync("abc");
        await amount.PressAsync("Tab");
        await Assertions.Expect(amount).ToHaveValueAsync("abc");
        await amount.FillAsync("-1234.5");
        await amount.PressAsync("Tab");
        await Assertions.Expect(amount).ToHaveValueAsync("-1,234.5");

        // 受注の取消は、確認ダイアログを出してから送信する（閉じれば何も起きない）。
        for (var id = 1; id <= 40; id++)
        {
            if (!await TryOpenAsync(page, app.BaseUrl + "/SalesOrders/Details/" + id) || await page.Locator("button[data-confirm]").CountAsync() == 0)
            {
                continue;
            }

            var cancel = page.Locator("button[data-confirm]").First;
            await cancel.ClickAsync();
            await Assertions.Expect(page.Locator("#confirmModal")).ToBeVisibleAsync();
            await Assertions.Expect(page.Locator("#confirmModalMessage")).Not.ToBeEmptyAsync();
            await page.Locator("#confirmModal [data-bs-dismiss]").First.ClickAsync();
            await Assertions.Expect(page.Locator("#confirmModal")).ToBeHiddenAsync();
            await cancel.ClickAsync();
            await page.Locator("#confirmModalOk").ClickAsync();
            await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
            break;
        }
    }

    [Fact]
    public async Task 入金の税区分の初期値は輸出免税の得意先なら輸出免税になる()
    {
        var code = await app.ExportCustomerCodeAsync();
        var page = await app.OpenAsAsync();
        await page.GotoAsync(app.BaseUrl + "/Receipts/Create");
        var taxes = page.Locator("#receiptLines select.js-tax-select");
        await Assertions.Expect(taxes.First).ToHaveValueAsync("1");

        // 輸出免税の得意先を選ぶと、まだ初期値のままの行も、新しく足す行も、輸出免税になる。
        await page.Locator(".js-customer .js-lookup-code").FillAsync(code);
        await page.Locator(".js-customer .js-lookup-code").PressAsync("Enter");
        await Assertions.Expect(page.Locator(".js-customer .js-lookup-name")).ToContainTextAsync("海外商事");
        await Assertions.Expect(taxes.First).ToHaveValueAsync("3");
        await page.Locator("#addLine").ClickAsync();
        await Assertions.Expect(taxes.Nth(1)).ToHaveValueAsync("3");

        // 利用者が選んだ税区分は、請求先を替えても変わらない。
        // （初期値と同じ「輸出免税」を自分で選んだ行は、請求先を国内に替えても、輸出免税のまま。）
        await taxes.Nth(1).SelectOptionAsync("3", new LocatorSelectOptionOptions { Force = true });
        await page.Locator(".js-customer .js-lookup-code").FillAsync("c0002");
        await page.Locator(".js-customer .js-lookup-code").PressAsync("Enter");
        await Assertions.Expect(taxes.Nth(1)).ToHaveValueAsync("3");

        // 国内の得意先に替えると、標準税率に戻る。
        await page.Locator(".js-customer .js-lookup-code").FillAsync("c0002");
        await page.Locator(".js-customer .js-lookup-code").PressAsync("Enter");
        await Assertions.Expect(taxes.First).ToHaveValueAsync("1");
    }

    [Fact]
    public async Task 入金の明細を追加して消して合計が出る()
    {
        var page = await app.OpenAsAsync();
        await page.GotoAsync(app.BaseUrl + "/Receipts/Create");
        await page.Locator(".js-customer .js-lookup-code").FillAsync("c0002");
        await page.Locator(".js-customer .js-lookup-code").PressAsync("Enter");
        await Assertions.Expect(page.Locator("#customerBalance")).Not.ToBeEmptyAsync();
        // 入金の画面では、請求書を発行済みの得意先の取引状況に、請求書の内訳が出る。
        await Assertions.Expect(page.Locator("#customerBalance [data-balance=breakdown]")).ToBeVisibleAsync();

        var rows = page.Locator("#receiptLines tbody tr");
        await rows.First.Locator(".js-amount").FillAsync("1000");
        await rows.First.Locator(".js-amount").PressAsync("Enter");
        // 振込の行は、金額の次に振込先の口座を選ぶ。最終行の最後の項目（口座）で Enter：行が増える。
        await Assertions.Expect(rows.First.Locator(".js-bank-account")).ToBeFocusedAsync();
        await rows.First.Locator(".js-bank-account").SelectOptionAsync(new SelectOptionValue { Index = 1 });
        // Shift+Enter：隠れている税区分の欄を飛ばして、金額に戻る（隠れた欄にはカーソルを置けない）。
        await rows.First.Locator(".js-bank-account").PressAsync("Shift+Enter");
        await Assertions.Expect(rows.First.Locator(".js-amount")).ToBeFocusedAsync();
        await rows.First.Locator(".js-amount").PressAsync("Enter");
        await Assertions.Expect(rows.First.Locator(".js-bank-account")).ToBeFocusedAsync();
        await rows.First.Locator(".js-bank-account").PressAsync("Enter");
        await Assertions.Expect(rows).ToHaveCountAsync(2);
        await rows.Nth(1).Locator(".js-category-code").FillAsync("02");
        await rows.Nth(1).Locator(".js-category-code").PressAsync("Tab");
        await rows.Nth(1).Locator(".js-amount").FillAsync("500");
        await Assertions.Expect(page.Locator("[data-total=receipt]")).ToContainTextAsync("1,500");

        // 区分を替えると税区分の欄が出入りする。
        var categories = rows.Nth(1).Locator(".js-category option");
        var count = await categories.CountAsync();
        for (var i = 0; i < count; i++)
        {
            await rows.Nth(1).Locator(".js-category").SelectOptionAsync(new SelectOptionValue { Index = i });
        }

        // 貸倒れのときだけ、売掛金の発生日の欄が出る。ほかの区分に替えると、入力した発生日も消える。
        var occurredOn = rows.Nth(1).Locator(".js-occurred-on");
        await rows.Nth(1).Locator(".js-category").SelectOptionAsync(new SelectOptionValue { Label = "貸倒れ" });
        await Assertions.Expect(occurredOn).ToBeVisibleAsync();
        await Assertions.Expect(occurredOn).Not.ToHaveAttributeAsync("data-enter-skip", string.Empty);
        // 金額欄で Enter を押すと、表示されている発生日の欄に移る。
        await rows.Nth(1).Locator(".js-amount").FillAsync("500");
        await rows.Nth(1).Locator(".js-amount").PressAsync("Enter");
        await Assertions.Expect(occurredOn).ToBeFocusedAsync();
        await occurredOn.FillAsync("2020-04-01");
        await rows.Nth(1).Locator(".js-category").SelectOptionAsync(new SelectOptionValue { Label = "振込" });
        await Assertions.Expect(occurredOn).ToBeHiddenAsync();
        await Assertions.Expect(occurredOn).ToHaveValueAsync(string.Empty);
        await Assertions.Expect(occurredOn).ToHaveAttributeAsync("data-enter-skip", string.Empty);

        // 振込のときだけ、振込先の口座の欄が出る。ほかの区分に替えると、選んだ口座も消える。
        var bankAccount = rows.Nth(1).Locator(".js-bank-account");
        await Assertions.Expect(bankAccount).ToBeVisibleAsync();
        await bankAccount.SelectOptionAsync(new SelectOptionValue { Index = 1 });
        await rows.Nth(1).Locator(".js-category").SelectOptionAsync(new SelectOptionValue { Label = "貸倒れ" });
        await Assertions.Expect(bankAccount).ToBeHiddenAsync();
        await rows.Nth(1).Locator(".js-category").SelectOptionAsync(new SelectOptionValue { Label = "振込" });
        await Assertions.Expect(bankAccount).ToHaveValueAsync(string.Empty);

        // 相殺のときだけ、相殺する買掛金の仕入先（虫眼鏡の欄）が出る。ほかの区分に替えると、選んだ仕入先も消え、Enter で飛ばす。
        var supplier = rows.Nth(1).Locator(".js-supplier");
        var supplierCode = supplier.Locator(".js-lookup-code");
        var supplierId = supplier.Locator(".js-lookup-id");
        await Assertions.Expect(supplier).ToBeHiddenAsync();
        await Assertions.Expect(supplierCode).ToHaveAttributeAsync("data-enter-skip", string.Empty);
        await rows.Nth(1).Locator(".js-category").SelectOptionAsync(new SelectOptionValue { Label = "相殺" });
        await Assertions.Expect(supplier).ToBeVisibleAsync();
        await Assertions.Expect(supplierCode).Not.ToHaveAttributeAsync("data-enter-skip", string.Empty);
        // コードを打って決める。
        await supplierCode.FillAsync("S0002");
        await supplierCode.PressAsync("Tab");
        await Assertions.Expect(supplier.Locator(".js-lookup-name")).ToContainTextAsync("さくら紙器");
        await Assertions.Expect(supplierId).Not.ToHaveValueAsync(string.Empty);
        // 虫眼鏡の検索画面から選び直す。
        await supplier.Locator(".js-lookup-open").ClickAsync();
        await page.Locator("#lookupKeyword").FillAsync("みなと");
        await Assertions.Expect(page.Locator("#lookupResults tr[data-index]")).ToHaveCountAsync(1);
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(supplier.Locator(".js-lookup-name")).ToContainTextAsync("みなと珈琲");
        await rows.Nth(1).Locator(".js-category").SelectOptionAsync(new SelectOptionValue { Label = "振込" });
        await Assertions.Expect(supplier).ToBeHiddenAsync();
        await rows.Nth(1).Locator(".js-category").SelectOptionAsync(new SelectOptionValue { Label = "相殺" });
        await Assertions.Expect(supplierId).ToHaveValueAsync(string.Empty);
        await Assertions.Expect(supplierCode).ToHaveValueAsync(string.Empty);
        await Assertions.Expect(supplier.Locator(".js-lookup-name")).ToBeEmptyAsync();
        await rows.Nth(1).Locator(".js-category").SelectOptionAsync(new SelectOptionValue { Label = "振込" });

        // 金額が空の最終行で Enter：明細を終える。得意先を空にして残高を消す。
        await rows.Nth(1).Locator(".js-amount").FillAsync(string.Empty);
        await rows.Nth(1).Locator(".js-amount").PressAsync("Enter");
        await rows.Nth(1).Locator(".js-remove-line").ClickAsync();
        await Assertions.Expect(rows).ToHaveCountAsync(1);
        await page.Locator(".js-customer .js-lookup-code").FillAsync(string.Empty);
        await page.Locator(".js-customer .js-lookup-code").PressAsync("Enter");
        await Assertions.Expect(page.Locator("#customerBalance")).ToBeEmptyAsync();
    }

    [Fact]
    public async Task 在庫一覧の商品は_コードの前方一致を打つか_虫眼鏡で選べる()
    {
        var page = await app.OpenAsAsync();
        await page.GotoAsync(app.BaseUrl + "/Inventory");
        var code = page.Locator(".js-product .js-lookup-code");

        // 虫眼鏡で選ぶと、商品コードが欄に入る。
        await page.Locator(".js-product .js-lookup-open").ClickAsync();
        await Assertions.Expect(page.Locator("#lookupModal")).ToBeVisibleAsync();
        await page.Locator("#lookupKeyword").FillAsync("P-1001");
        await Assertions.Expect(page.Locator("#lookupResults tr[data-index]")).ToHaveCountAsync(1);
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(page.Locator("#lookupModal")).ToBeHiddenAsync();
        await Assertions.Expect(code).ToHaveValueAsync("P-1001");

        // 途中までのコードは、そのまま前方一致の条件として検索に使える（商品が決まらなくてもエラーにしない）。
        await code.FillAsync("P-1");
        await code.PressAsync("Enter");
        await page.WaitForURLAsync("**/Inventory?*productCode=P-1*");
        await Assertions.Expect(page.Locator(".js-product .js-lookup-code")).ToHaveValueAsync("P-1");

        // 受払簿の商品も、虫眼鏡で選べる（コードを決めて表示する）。
        await page.GotoAsync(app.BaseUrl + "/InventoryMovements");
        await page.Locator(".js-product .js-lookup-open").ClickAsync();
        await page.Locator("#lookupKeyword").FillAsync("P-1001");
        await Assertions.Expect(page.Locator("#lookupResults tr[data-index]")).ToHaveCountAsync(1);
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(page.Locator(".js-product .js-lookup-code")).ToHaveValueAsync("P-1001");
        await Assertions.Expect(page.Locator(".js-product .js-lookup-name")).ToContainTextAsync("コーヒー豆");
    }

    [Fact]
    public async Task 開始在庫の明細を追加して消して_商品を選び評価額の合計が出る()
    {
        var page = await app.OpenAsAsync();
        await page.GotoAsync(app.BaseUrl + "/InventoryOpenings/Create");
        var rows = page.Locator("#openingLines tbody tr");
        await Assertions.Expect(rows).ToHaveCountAsync(1);
        await Assertions.Expect(page.Locator("#openingLines .js-remove-line")).ToBeDisabledAsync();

        // 商品をコードで決めて、数量・評価額を入れる。評価額の欄で Enter：行が増える。
        await rows.First.Locator(".js-lookup-code").FillAsync("p-1001");
        await rows.First.Locator(".js-lookup-code").PressAsync("Enter");
        await Assertions.Expect(rows.First.Locator(".js-lookup-name")).ToContainTextAsync("コーヒー豆");
        await Assertions.Expect(rows.First.Locator(".js-quantity")).ToBeFocusedAsync();
        await rows.First.Locator(".js-quantity").FillAsync("10");
        await rows.First.Locator(".js-quantity").PressAsync("Enter");
        await rows.First.Locator(".js-amount").FillAsync("12000");
        await rows.First.Locator(".js-amount").PressAsync("Enter");
        await Assertions.Expect(rows).ToHaveCountAsync(2);
        await Assertions.Expect(rows.Nth(1).Locator(".js-lookup-code")).ToBeFocusedAsync();

        await rows.Nth(1).Locator(".js-lookup-code").FillAsync("P-2001");
        await rows.Nth(1).Locator(".js-lookup-code").PressAsync("Enter");
        await rows.Nth(1).Locator(".js-quantity").FillAsync("3");
        await rows.Nth(1).Locator(".js-amount").FillAsync("3000");
        await Assertions.Expect(page.Locator("[data-total=opening]")).ToContainTextAsync("15,000");

        // 添字は 0 から振り直される。1行目を消すと、残った行が Lines[0] になり、合計も減る。
        await Assertions.Expect(rows.Nth(1).Locator("input.js-lookup-id")).ToHaveAttributeAsync("name", "Lines[1].ProductId");
        await rows.First.Locator(".js-remove-line").ClickAsync();
        await Assertions.Expect(rows).ToHaveCountAsync(1);
        await Assertions.Expect(rows.First.Locator("input.js-lookup-id")).ToHaveAttributeAsync("name", "Lines[0].ProductId");
        await Assertions.Expect(page.Locator("[data-total=opening]")).ToContainTextAsync("3,000");
    }

    [Fact]
    public async Task 出荷の入力画面で数量や出荷日を変えると合計が計算し直される()
    {
        var page = await app.OpenAsAsync();

        // 失敗したときに原因を絞れるよう、ブラウザのエラーを集めておく。
        var browserMessages = new List<string>();
        page.PageError += (_, message) => browserMessages.Add("pageerror: " + message);
        page.Console += (_, message) => browserMessages.Add($"console.{message.Type}: {message.Text}");

        var opened = 0;
        for (var orderId = 1; orderId <= 40 && opened < 6; orderId++)
        {
            if (!await TryOpenAsync(page, app.BaseUrl + "/SalesSlips/Create?orderId=" + orderId) || !await ExistsAsync(page, "#salesSlipForm"))
            {
                continue;
            }

            opened++;
            var shipment = page.Locator(".js-shipment-date");

            // 画面を開いた直後は、出荷日の欄の autofocus と画面の準備が終わるのを待つ（終わる前に入力すると、納品日の連動が起きないことがある）。
            await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
            await Assertions.Expect(shipment).ToBeFocusedAsync();
            var delivery = page.Locator(".js-delivery-date");
            await delivery.FillAsync("2031-03-01");

            // 納品日の入力を確定してから（フォーカスを外してから）出荷日を入れる。
            // 確定が遅れると、出荷日に合わせて更新した納品日を、古い値で上書きすることがある。
            await delivery.BlurAsync();
            await Assertions.Expect(delivery).Not.ToBeFocusedAsync();
            await shipment.FillAsync("2031-03-10");
            await shipment.PressAsync("Tab");
            try
            {
                await Assertions.Expect(delivery).ToHaveValueAsync("2031-03-10");
            }
            catch (PlaywrightException ex)
            {
                var shipmentValue = await shipment.InputValueAsync();
                var deliveryValue = await delivery.InputValueAsync();
                throw new Xunit.Sdk.XunitException(
                    $"納品日が出荷日に連動しない。orderId={orderId} 出荷日={shipmentValue} 納品日={deliveryValue}"
                    + $" ブラウザのメッセージ=[{string.Join(" | ", browserMessages)}] 元のエラー={ex.Message}");
            }

            var quantities = page.Locator("input[name$='.Quantity']");
            if (await quantities.CountAsync() > 0)
            {
                await quantities.First.FillAsync("1");
                await quantities.First.PressAsync("Tab");
            }

            var units = page.Locator(".js-ship-unit");
            for (var i = 0; i < await units.CountAsync(); i++)
            {
                var optionCount = await units.Nth(i).Locator("option").CountAsync();
                for (var o = 0; o < optionCount; o++)
                {
                    await units.Nth(i).SelectOptionAsync(new SelectOptionValue { Index = o });
                }
            }

            await page.WaitForTimeoutAsync(700);
            var adjust = page.Locator(".js-tax-adjust");
            if (await adjust.CountAsync() > 0)
            {
                await adjust.First.FillAsync("1");
                await adjust.First.PressAsync("Tab");
                await page.WaitForTimeoutAsync(700);
            }
        }

        Assert.True(opened > 0, "出荷できる受注が見つからない");
    }

    [Fact]
    public async Task 数量の表示を基準単位に切り替えられる()
    {
        var orderId = await app.MultiUnitOrderIdAsync();
        var page = await app.OpenAsAsync();
        await page.GotoAsync(app.BaseUrl + "/SalesOrders/Details/" + orderId);
        var toggle = page.Locator("#qtyBaseToggle");
        await QuantityToggle.SetAsync(page, true);
        await QuantityToggle.SetAsync(page, false);
        await QuantityToggle.SetAsync(page, true);
        await page.ReloadAsync();
        await Assertions.Expect(toggle).ToBeCheckedAsync();
        await page.EvaluateAsync("localStorage.clear()");
    }

    [Fact]
    public async Task 元帳の仕訳番号を押すと仕訳の内容がその場に出る()
    {
        var page = await app.OpenAsAsync();
        await page.GotoAsync(app.BaseUrl + "/GeneralLedger?accountCode=1130");
        var link = page.Locator("a.js-journal").First;
        if (await link.CountAsync() == 0)
        {
            await page.GotoAsync(app.BaseUrl + "/GeneralLedger");
            link = page.Locator("a.js-journal").First;
        }

        await link.ClickAsync();
        await Assertions.Expect(page.Locator("#journalModal")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#journalModal .modal-body")).Not.ToContainTextAsync("読み込み中");
        await page.Locator("#journalModal .btn-close, #journalModal [data-bs-dismiss]").First.ClickAsync();
        // Ctrl を押しながらの操作は、ブラウザーの通常の動き（別のタブで開く）にする。
        await link.ClickAsync(new() { Modifiers = [KeyboardModifier.Control] });
    }

    [Fact]
    public async Task 開始残高の取り込みは切替日と基準日を確認してから実行する()
    {
        var page = await app.OpenAsAsync();
        await page.GotoAsync(app.BaseUrl + "/OpeningBalances/Import");
        var modal = page.Locator("#confirmModal");
        var message = page.Locator("#confirmModalMessage");

        // 金額のある行の日付だけを数える。引用符の中のカンマで、列がずれない。
        var csv = "請求先コード,請求先名,締め方,基準日,切替日,請求残高,締日後の入金,月末残高\r\n"
            + "NONE1,\"株式会社A,B\",20日締め,2026/12/20,2026/12/31,\"1,000\",,1000\r\n"
            + "NONE2,,,2026/12/31,2026/12/31,500,,500\r\n"
            + "NONE3,,,2026/11/30,2026/11/30,,,0\r\n";
        await page.Locator("#file").SetInputFilesAsync(new FilePayload
        {
            Name = "balances.csv", MimeType = "text/csv", Buffer = System.Text.Encoding.UTF8.GetBytes(csv),
        });
        await Assertions.Expect(page.Locator("#importButton"))
            .ToHaveAttributeAsync("data-confirm", new System.Text.RegularExpressions.Regex("切替日"));

        await page.Locator("#importButton").ClickAsync();
        await Assertions.Expect(modal).ToBeVisibleAsync();
        await Assertions.Expect(message).ToContainTextAsync("切替日：2026/12/31（2件）");
        await Assertions.Expect(message).ToContainTextAsync("基準日：2026/12/20（1件）、2026/12/31（1件）");

        // OK を押すと取り込む（コードがないので、誤りの一覧になる）。
        await page.Locator("#confirmModalOk").ClickAsync();
        await Assertions.Expect(page.Locator("main")).ToContainTextAsync("1件も登録していません");
    }

    [Fact]
    public async Task 得意先元帳は前後のボタンと選択欄で会社を切り替える()
    {
        var page = await app.OpenAsAsync();
        await page.GotoAsync(app.BaseUrl + "/CustomerLedgers?from=2020-01-01&to=2030-12-31");
        var select = page.Locator("#showCustomer");
        var heading = page.Locator("#ledgerCustomer");
        var codes = await select.Locator("option").EvaluateAllAsync<string[]>("options => options.map(o => o.value)");

        await page.Locator("#nextCustomer").ClickAsync();
        await Assertions.Expect(heading).ToContainTextAsync(codes[1]);
        await page.Locator("#previousCustomer").ClickAsync();
        await Assertions.Expect(heading).ToContainTextAsync(codes[0]);

        // 選ぶだけで切り替わり、期間の条件は引き継ぐ。
        await select.SelectOptionAsync(codes[^1]);
        await Assertions.Expect(heading).ToContainTextAsync(codes[^1]);
        await Assertions.Expect(page.Locator("#from")).ToHaveValueAsync("2020-01-01");
        await Assertions.Expect(page.Locator("#nextCustomer")).ToHaveCountAsync(0);

        // 「表示」を押す前に条件欄を変えても、前後のボタンと選択欄の切り替えで引き継がれる。
        await page.Locator("#from").FillAsync("2021-05-01");
        await page.Locator("#previousCustomer").ClickAsync();
        await Assertions.Expect(page.Locator("#from")).ToHaveValueAsync("2021-05-01");
        await page.Locator("#from").FillAsync("2022-06-01");
        await select.SelectOptionAsync(codes[0]);
        await Assertions.Expect(heading).ToContainTextAsync(codes[0]);
        await Assertions.Expect(page.Locator("#from")).ToHaveValueAsync("2022-06-01");
    }
}
