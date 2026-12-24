using System.Net;
using System.Text;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Reports;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>受注残一覧（残のある明細だけ、ケースの換算、絞り込み、並びと小計、値引き、ページ、出力）の確認。</summary>
public class OrderBacklogTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    /// <summary>今日（サービスと同じ時計で取る）。</summary>
    private DateOnly Today => Factory.Services.GetRequiredService<TimeProvider>().Today();

    /// <summary>受注の明細1行の指定。商品コードが null なら品名の直接入力（手数料など）。</summary>
    private sealed record Spec(string? Product, decimal Quantity, decimal Price, string? Unit = null, decimal? Conversion = null, LineBehavior Behavior = LineBehavior.Normal, decimal? Amount = null);

    private async Task<int> CustomerAsync(string code, int? staffId = null, RoundingMode? amountRounding = null, RevenueRecognitionBasis basis = RevenueRecognitionBasis.Shipment)
    {
        var customer = new Customer { Code = code, Name = $"残の会社{code}", ClosingDayValues = [10, 20], StaffEmployeeId = staffId, AmountRounding = amountRounding, RevenueRecognitionBasis = basis };
        await DbAsync(async db =>
        {
            db.Add(customer);
            return await db.SaveChangesAsync();
        });
        return customer.Id;
    }

    private async Task<int> EmployeeAsync(string code)
    {
        var employee = new Employee { Code = code, Name = $"担当{code}" };
        await DbAsync(async db =>
        {
            db.Add(employee);
            return await db.SaveChangesAsync();
        });
        return employee.Id;
    }

    /// <summary>受注を登録する。</summary>
    private async Task<int> OrderAsync(int customerId, DateOnly date, DateOnly? requested, int? staffId, params Spec[] specs)
    {
        var lines = new List<SalesOrderLineInput>();
        foreach (var spec in specs)
        {
            var productId = spec.Product is null ? (int?)null : await DbAsync(db => db.Products.Where(p => p.Code == spec.Product).Select(p => p.Id).SingleAsync());
            var categoryId = spec.Behavior == LineBehavior.Normal && spec.Product is not null
                ? (int?)null
                : await DbAsync(db => db.LineCategories.Where(c => c.SlipKind == SlipKind.SalesOrder && c.Behavior == (spec.Behavior == LineBehavior.Normal ? LineBehavior.Fee : spec.Behavior)).Select(c => c.Id).FirstAsync());
            lines.Add(new SalesOrderLineInput
            {
                LineCategoryId = categoryId,
                ProductId = productId,
                ProductName = productId is null ? "手入力の品" : null,
                Quantity = spec.Quantity,
                UnitPrice = spec.Price,
                ProductUnit = spec.Unit,
                ConversionQuantity = spec.Conversion,
                Amount = spec.Amount,
            });
        }

        return await WithAsync(sp => sp.GetRequiredService<SalesOrderService>().CreateAsync(new SalesOrderInput
        {
            CustomerId = customerId,
            OrderDate = date,
            RequestedDeliveryDate = requested,
            StaffEmployeeId = staffId,
            Lines = lines,
        }));
    }

    /// <summary>受注を出荷する（数量を指定しなければ受注残の全部）。</summary>
    private Task<int> ShipAsync(int orderId, decimal? quantity = null, string? unit = null)
        => WithAsync(async sp =>
        {
            var shipments = sp.GetRequiredService<ShipmentService>();
            var (_, input) = await shipments.PrepareAsync(orderId);
            if (quantity is { } q)
            {
                input.Lines[0].Quantity = q;
                input.Lines[0].Unit = unit;
            }

            return await shipments.CreateAsync(input);
        });

    /// <summary>受注の明細（1行目）の受注残をすべて失注にする（restore が true なら失注を戻す）。</summary>
    private Task<int> LoseAsync(int orderId, bool restore = false)
        => WithAsync(async sp =>
        {
            var orders = sp.GetRequiredService<SalesOrderService>();
            await orders.SetLostAsync(orderId, 1, restore, (await orders.GetDetailAsync(orderId)).RowVersion);
            return 0;
        });

    /// <summary>伝票の行バージョン。</summary>
    private async Task<string> SlipRowVersionAsync(int slipId)
        => Convert.ToBase64String(await DbAsync(db => db.SalesSlips.Where(s => s.Id == slipId).Select(s => s.RowVersion).SingleAsync()));

    /// <summary>
    /// ケース（10箱）で2ケース受注して、5箱を出荷する。出荷の時点で売上に計上する得意先（既定）の伝票は計上済み、
    /// 検収基準の得意先の伝票は未検収になる。
    /// </summary>
    private async Task<(int Order, int Slip)> ShippedCaseOrderAsync(string customerCode, RevenueRecognitionBasis basis = RevenueRecognitionBasis.Shipment)
    {
        var customerId = await CustomerAsync(customerCode, basis: basis);
        var order = await OrderAsync(customerId, Today.AddDays(-5), null, null, new Spec("P-2003", 2, 1_050, "ケース", 10));
        return (order, await ShipAsync(order, 5, "箱"));
    }

    private async Task<OrderBacklogLine?> OnlyLineAsync(string customerCode)
        => Lines(await BuildAsync(Only(customerCode))).SingleOrDefault();

    /// <summary>受注を取り消す。</summary>
    private Task<int> CancelOrderAsync(int orderId)
        => WithAsync(async sp =>
        {
            var orders = sp.GetRequiredService<SalesOrderService>();
            await orders.CancelAsync(orderId, (await orders.GetDetailAsync(orderId)).RowVersion);
            return 0;
        });

    private Task<OrderBacklogModel> BuildAsync(OrderBacklogQuery query)
        => WithAsync(sp => sp.GetRequiredService<OrderBacklogService>().BuildAsync(query));

    private static OrderBacklogQuery Only(string code, OrderBacklogSort sort = OrderBacklogSort.Date, string? product = null, string? staff = null, bool overdue = false, DateOnly? from = null, DateOnly? to = null)
        => new(from, to, sort, staff, code, code, product, overdue);

    private static IEnumerable<OrderBacklogLine> Lines(OrderBacklogModel model) => model.Entries.Where(e => e.Line is not null).Select(e => e.Line!);

    [Fact]
    public async Task 受注残がある明細だけが出て一部出荷した明細は出荷した分を引く()
    {
        var customerId = await CustomerAsync("T-OB01");
        var date = Today.AddDays(-3);
        await OrderAsync(customerId, date, null, null, new Spec("P-2001", 4, 3_150));                 // 手つかず
        var partial = await OrderAsync(customerId, date, null, null, new Spec("P-2003", 10, 105));    // 4箱出荷 → 残6
        await ShipAsync(partial, 4);
        var shipped = await OrderAsync(customerId, date, null, null, new Spec("P-2003", 3, 105));     // 全部出荷
        await ShipAsync(shipped);
        var lost = await OrderAsync(customerId, date, null, null, new Spec("P-2001", 2, 3_150));      // 失注
        await LoseAsync(lost);
        var cancelled = await OrderAsync(customerId, date, null, null, new Spec("P-2001", 2, 3_150)); // 取消
        await CancelOrderAsync(cancelled);

        var model = await BuildAsync(Only("T-OB01"));

        var lines = Lines(model).ToList();
        Assert.Equal(2, lines.Count);
        Assert.Equal(["P-2001", "P-2003"], lines.Select(l => l.ProductCode));
        Assert.Equal((10m, 4m, 6m, 630m), (lines[1].OrderedQuantity, lines[1].ShippedQuantity, lines[1].RemainingQuantity, lines[1].RemainingAmount));
        Assert.Equal("6箱", lines[1].RemainingText);
        Assert.Equal(12_600m + 630m, model.Total.Amount);
        Assert.Equal(2, model.Total.Count);
    }

    [Fact]
    public async Task ケースで受注した残は受注の単位と基準単位で出て小計は基準単位で足す()
    {
        var customerId = await CustomerAsync("T-OB02");
        // ペーパーフィルター（P-2003）は箱が基本単位で、ケース＝10箱。2ケース（20箱）のうち5箱を出荷する。
        var order = await OrderAsync(customerId, Today.AddDays(-2), null, null, new Spec("P-2003", 2, 1_050, "ケース", 10));
        await ShipAsync(order, 5, "箱");

        var model = await BuildAsync(Only("T-OB02", OrderBacklogSort.Product));

        var line = Assert.Single(Lines(model));
        Assert.Equal((20m, 5m, 15m), (line.OrderedQuantity, line.ShippedQuantity, line.RemainingQuantity));
        Assert.Equal(("2ケース", "5箱", "1ケース5箱"), (line.OrderedText, line.ShippedText, line.RemainingText));
        Assert.Equal(1_575m, line.RemainingAmount); // 15箱 × 1,050 ÷ 10
        var subtotal = model.Entries.Single(e => e.IsSubtotal).Totals!;
        Assert.Equal((15m, "箱", 1_575m), (subtotal.Quantity, subtotal.QuantityUnit, subtotal.Amount));
    }

    [Fact]
    public async Task 受注日と担当者と商品と納期超過で絞り込める()
    {
        var staff = await EmployeeAsync("T-OE1");
        var customerId = await CustomerAsync("T-OB03");
        await OrderAsync(customerId, Today.AddDays(-20), Today.AddDays(-5), staff, new Spec("P-2003", 1, 100));   // 超過・担当あり
        await OrderAsync(customerId, Today.AddDays(-10), Today, null, new Spec("P-2001", 1, 200));                 // 納期は今日（超過ではない）
        await OrderAsync(customerId, Today.AddDays(-1), null, null, new Spec("P-2003", 1, 400));                   // 納期なし（超過ではない）
        await OrderAsync(customerId, Today.AddDays(-2), Today.AddDays(-1), null, new Spec("P-2001", 1, 800));      // 超過

        Assert.Equal(4, Lines(await BuildAsync(Only("T-OB03"))).Count());
        Assert.Equal([100m, 800m], Lines(await BuildAsync(Only("T-OB03", overdue: true))).Select(l => l.RemainingAmount).Order());
        Assert.Equal([100m], Lines(await BuildAsync(Only("T-OB03", staff: "T-OE1"))).Select(l => l.RemainingAmount));
        Assert.Equal([200m, 800m], Lines(await BuildAsync(Only("T-OB03", product: "ｐ－２００１"))).Select(l => l.RemainingAmount).Order());
        Assert.Equal([200m, 400m, 800m], Lines(await BuildAsync(Only("T-OB03", from: Today.AddDays(-10)))).Select(l => l.RemainingAmount).Order());
        Assert.Equal([100m], Lines(await BuildAsync(Only("T-OB03", to: Today.AddDays(-15)))).Select(l => l.RemainingAmount));

        var overdue = Lines(await BuildAsync(Only("T-OB03", overdue: true))).ToList();
        Assert.All(overdue, l => Assert.Equal("納期超過", l.Note));
        Assert.All(Lines(await BuildAsync(Only("T-OB03"))).Where(l => !l.IsOverdue), l => Assert.Equal(string.Empty, l.Note));
        var header = await BuildAsync(Only("T-OB03", staff: "T-OE1", overdue: true, from: Today.AddDays(-30)));
        Assert.Contains("T-OE1", header.Conditions, StringComparison.Ordinal);
        Assert.Contains("納期超過のみ", header.Conditions, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 並びごとに明細の順と小計と合計がそろう()
    {
        var a = await CustomerAsync("T-OB04");
        var b = await CustomerAsync("T-OB05");
        await OrderAsync(a, Today.AddDays(-5), Today.AddDays(9), null, new Spec("P-2003", 1, 100));
        await OrderAsync(a, Today.AddDays(-6), null, null, new Spec("P-2001", 1, 200), new Spec(null, 1, 50, Behavior: LineBehavior.Fee));
        await OrderAsync(b, Today.AddDays(-7), Today.AddDays(3), null, new Spec("P-2001", 1, 400));
        await OrderAsync(a, Today.AddDays(-4), Today.AddDays(1), null, new Spec("P-2003", 1, 800));

        async Task<OrderBacklogModel> Sorted(OrderBacklogSort sort) => await BuildAsync(new OrderBacklogQuery(null, null, sort, null, "T-OB04", "T-OB05"));
        static string[] Amounts(OrderBacklogModel m) => [.. Lines(m).Select(l => $"{l.RemainingAmount:0}")];

        var byDate = await Sorted(OrderBacklogSort.Date);
        Assert.Equal(["400", "200", "50", "100", "800"], Amounts(byDate));
        Assert.DoesNotContain(byDate.Entries, e => e.IsSubtotal);

        var byDelivery = await Sorted(OrderBacklogSort.Delivery);
        Assert.Equal(["800", "400", "100", "200", "50"], Amounts(byDelivery)); // 納期の近い順、納期なしは最後

        var byCustomer = await Sorted(OrderBacklogSort.Customer);
        Assert.Equal(["200", "50", "100", "800", "400"], Amounts(byCustomer));
        Assert.Equal([1150m, 400m], byCustomer.Entries.Where(e => e.IsSubtotal).Select(e => e.Totals!.Amount));

        var byProduct = await Sorted(OrderBacklogSort.Product);
        Assert.Equal(["400", "200", "100", "800", "50"], Amounts(byProduct)); // P-2001, P-2003, 商品なし
        var productTotals = byProduct.Entries.Where(e => e.IsSubtotal).ToList();
        Assert.Equal([600m, 900m, 50m], productTotals.Select(e => e.Totals!.Amount));
        Assert.Equal([2m, 2m, null], productTotals.Select(e => e.Totals!.Quantity));
        Assert.Contains("商品なし", productTotals[2].Label, StringComparison.Ordinal);

        var both = await Sorted(OrderBacklogSort.CustomerProduct);
        Assert.Equal([1, 1, 1, 2, 1, 2], both.Entries.Where(e => e.IsSubtotal).Select(e => e.Level));
        Assert.Contains("商品なし", both.Entries.Where(e => e.IsSubtotal).ElementAt(2).Label, StringComparison.Ordinal); // 得意先ごとに、商品なしは最後
        Assert.Equal(1_550m, both.Total.Amount);
        Assert.Equal(5, both.Total.Count);
        Assert.Equal(both.Total.Amount, both.Entries.Where(e => e.Level == 2).Sum(e => e.Totals!.Amount));
    }

    [Fact]
    public async Task 値引きの行の受注残の金額はマイナスになる()
    {
        var customerId = await CustomerAsync("T-OB07");
        await OrderAsync(customerId, Today.AddDays(-1), null, null, new Spec("P-2001", 1, 1_000), new Spec(null, 1, 300, Behavior: LineBehavior.Discount));

        var model = await BuildAsync(Only("T-OB07"));

        Assert.Equal([1_000m, -300m], Lines(model).Select(l => l.RemainingAmount));
        Assert.Equal(700m, model.Total.Amount);
    }

    [Fact]
    public async Task 条件の誤りは断る()
    {
        await Assert.ThrowsAsync<DomainException>(() => BuildAsync(new OrderBacklogQuery(Today, Today.AddDays(-1))));
        await Assert.ThrowsAsync<DomainException>(() => BuildAsync(new OrderBacklogQuery(null, null, ProductCode: "P-NONE")));
        await Assert.ThrowsAsync<DomainException>(() => BuildAsync(new OrderBacklogQuery(null, null, (OrderBacklogSort)99)));
        await Assert.ThrowsAsync<DomainException>(() => BuildAsync(new OrderBacklogQuery(null, null, StaffCode: "T-NONE")));
    }

    [Fact]
    public async Task 画面は100行ずつに分けCSVとPDFを出し権限がないと開けない()
    {
        var customerId = await CustomerAsync("T-OB06");
        // 1つの受注は50行まで。50 + 50 + 1 の3件で101明細にする。
        foreach (var count in new[] { 50, 50, 1 })
        {
            await OrderAsync(customerId, Today.AddDays(-1), null, null, [.. Enumerable.Range(0, count).Select(_ => new Spec("P-2003", 1, 10))]);
        }

        var client = Factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("sales@demo.local");
        const string Query = "customerCodeFrom=T-OB06&customerCodeTo=T-OB06";
        var page1 = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri($"/OrderBacklog?{Query}", UriKind.Relative)));
        var page2 = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri($"/OrderBacklog?{Query}&page=2", UriKind.Relative)));
        Assert.Contains("全 101 件", page1, StringComparison.Ordinal);
        Assert.Equal(100, System.Text.RegularExpressions.Regex.Count(page1, "href=\"/SalesOrders/Details/"));
        Assert.Contains("合計　101件", page2, StringComparison.Ordinal);

        var csv = Encoding.UTF8.GetString(await client.GetByteArrayAsync(new Uri($"/OrderBacklog/Csv?{Query}", UriKind.Relative)));
        var rows = csv.TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.StartsWith("受注日,受注番号,行,得意先コード,得意先名,商品コード,商品名,区分,希望納期,受注数量,出荷済,受注残,基準単位,受注の単位,換算数量,単価（受注の単位）,受注残金額（税抜。内税の行は税込）,備考", rows[0], StringComparison.Ordinal);
        Assert.Equal(102, rows.Length);

        var pdf = await client.GetByteArrayAsync(new Uri($"/OrderBacklog/Pdf?{Query}", UriKind.Relative));
        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/OrderBacklog/Csv?from=2030-02-01&to=2030-01-01", UriKind.Relative))).StatusCode);
        var anonymous = Factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.NotEqual(HttpStatusCode.OK, (await anonymous.GetAsync(new Uri("/OrderBacklog", UriKind.Relative))).StatusCode);
    }

    [Fact]
    public async Task 出荷を取り消すと受注残が元に戻る()
    {
        var (_, slip) = await ShippedCaseOrderAsync("T-OB10", RevenueRecognitionBasis.Acceptance); // 未検収の伝票だけ、出荷を取り消せる
        Assert.Equal(("1ケース5箱", 1_575m), ((await OnlyLineAsync("T-OB10"))!.RemainingText, (await OnlyLineAsync("T-OB10"))!.RemainingAmount));

        await WithAsync(async sp =>
        {
            await sp.GetRequiredService<SalesSlipService>().CancelShipmentAsync(slip, await SlipRowVersionAsync(slip));
            return 0;
        });

        var line = (await OnlyLineAsync("T-OB10"))!;
        Assert.Equal((20m, 0m, 20m, "2ケース", 2_100m), (line.OrderedQuantity, line.ShippedQuantity, line.RemainingQuantity, line.RemainingText, line.RemainingAmount));
    }

    [Fact]
    public async Task 計上後に赤伝を切ると受注残が元に戻る()
    {
        var (_, slip) = await ShippedCaseOrderAsync("T-OB11");
        Assert.Equal(15m, (await OnlyLineAsync("T-OB11"))!.RemainingQuantity);

        await WithAsync(async sp => await sp.GetRequiredService<SalesSlipService>().ReverseAsync(slip, Today, await SlipRowVersionAsync(slip)));

        var line = (await OnlyLineAsync("T-OB11"))!;
        Assert.Equal((20m, "2ケース"), (line.RemainingQuantity, line.RemainingText));
    }

    [Fact]
    public async Task 訂正で数量を減らすと減らした分が受注残に戻る()
    {
        var (_, slip) = await ShippedCaseOrderAsync("T-OB12");

        await WithAsync(async sp =>
        {
            var slips = sp.GetRequiredService<SalesSlipService>();
            var (_, input) = await slips.PrepareCorrectionAsync(slip);
            input.Lines[0].Quantity = 3; // 5箱 → 3箱
            return await slips.CorrectAsync(slip, input);
        });

        var line = (await OnlyLineAsync("T-OB12"))!;
        Assert.Equal((3m, 17m, "1ケース7箱"), (line.ShippedQuantity, line.RemainingQuantity, line.RemainingText));
    }

    [Fact]
    public async Task 失注にすると消え失注を戻すと再び出る()
    {
        var customerId = await CustomerAsync("T-OB13");
        var order = await OrderAsync(customerId, Today.AddDays(-1), null, null, new Spec("P-2001", 2, 3_150));

        await LoseAsync(order);
        Assert.Null(await OnlyLineAsync("T-OB13"));

        await LoseAsync(order, restore: true);
        Assert.Equal(6_300m, (await OnlyLineAsync("T-OB13"))!.RemainingAmount);
    }

    [Fact]
    public async Task 金額を直した明細は手つかずなら直した金額で出し一部出荷した残は数量と単価で出す()
    {
        var customerId = await CustomerAsync("T-OB14");
        // 4個 × 3,150 = 12,600 を 12,000 に直す。単価0・数量1の値引きは、金額だけ 300 を入れる。
        var order = await OrderAsync(customerId, Today.AddDays(-1), null, null,
            new Spec("P-2001", 4, 3_150, Amount: 12_000), new Spec(null, 1, 0, Behavior: LineBehavior.Discount, Amount: 300));

        Assert.Equal([12_000m, -300m], Lines(await BuildAsync(Only("T-OB14"))).Select(l => l.RemainingAmount));

        await ShipAsync(order, 1); // 1行目は1個だけ出荷 → 残3個は 3 × 3,150（2行目の値引きは、初期値の残の全部を出荷して残がなくなる）
        Assert.Equal([9_450m], Lines(await BuildAsync(Only("T-OB14"))).Select(l => l.RemainingAmount));
    }

    [Fact]
    public async Task CSVにケース受注の換算した数量と金額と備考が出る()
    {
        var customerId = await CustomerAsync("T-OB15");
        var order = await OrderAsync(customerId, Today.AddDays(-5), Today.AddDays(-1), null, new Spec("P-2003", 2, 1_050, "ケース", 10));
        await ShipAsync(order, 5, "箱");

        var csv = Encoding.UTF8.GetString(await WithAsync(sp => sp.GetRequiredService<OrderBacklogService>().CreateCsvAsync(Only("T-OB15"))));

        var row = csv.TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries)[1];
        Assert.Contains($",{Today.AddDays(-1):yyyy/MM/dd},20,5,15,箱,ケース,10,1050,1575,納期超過", row, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 担当者は受注の担当者で絞り得意先マスタの担当者では絞らない()
    {
        var orderStaff = await EmployeeAsync("T-OE2");
        var masterStaff = await EmployeeAsync("T-OE3");
        var withMaster = await CustomerAsync("T-OB16", masterStaff);
        var other = await CustomerAsync("T-OB17");
        await OrderAsync(withMaster, Today.AddDays(-1), null, orderStaff, new Spec("P-2001", 1, 100));
        await OrderAsync(other, Today.AddDays(-1), null, orderStaff, new Spec("P-2001", 1, 200));

        Assert.Equal([100m, 200m], (await BuildAsync(new OrderBacklogQuery(null, null, StaffCode: "T-OE2", CustomerCodeFrom: "T-OB16", CustomerCodeTo: "T-OB17"))).Entries.Select(e => e.Line!.RemainingAmount));
        Assert.Equal([100m], (await BuildAsync(Only("T-OB16", staff: "T-OE2"))).Entries.Select(e => e.Line!.RemainingAmount));
        Assert.Empty((await BuildAsync(new OrderBacklogQuery(null, null, StaffCode: "T-OE3", CustomerCodeFrom: "T-OB16", CustomerCodeTo: "T-OB17"))).Entries);
    }

    [Fact]
    public async Task サンプルの行は金額0で数量の小計には入る()
    {
        var customerId = await CustomerAsync("T-OB18");
        await OrderAsync(customerId, Today.AddDays(-1), null, null,
            new Spec("P-2003", 3, 100), new Spec("P-2003", 1, 100, Behavior: LineBehavior.Sample));

        var model = await BuildAsync(Only("T-OB18", OrderBacklogSort.Product));

        Assert.Equal([300m, 0m], Lines(model).Select(l => l.RemainingAmount));
        Assert.Equal(4m, model.Total.Quantity); // 売上3 + サンプル1（受注には返品の区分がない）
        Assert.Equal(300m, model.Total.Amount);
    }

    [Fact]
    public async Task 割り切れない換算の残は得意先の端数処理で円にする()
    {
        // 1ケース（10箱）を 1,005円で受注して3箱を出荷 → 残7箱は 7 × 1,005 ÷ 10 = 703.5円。
        foreach (var (code, rounding, expected) in new[] { ("T-OB19", RoundingMode.Floor, 703m), ("T-OB20", RoundingMode.HalfUp, 704m) })
        {
            var customerId = await CustomerAsync(code, amountRounding: rounding);
            var order = await OrderAsync(customerId, Today.AddDays(-1), null, null, new Spec("P-2003", 1, 1_005, "ケース", 10));
            await ShipAsync(order, 3, "箱");

            Assert.Equal(expected, (await OnlyLineAsync(code))!.RemainingAmount);
        }
    }

    [Fact]
    public async Task 受注日の範囲は開始日も終了日もその日を含む()
    {
        var customerId = await CustomerAsync("T-OB21");
        var date = Today.AddDays(-7);
        await OrderAsync(customerId, date, null, null, new Spec("P-2001", 1, 100));

        Assert.Single(Lines(await BuildAsync(Only("T-OB21", from: date, to: date))));
        Assert.Empty(Lines(await BuildAsync(Only("T-OB21", to: date.AddDays(-1)))));
        Assert.Empty(Lines(await BuildAsync(Only("T-OB21", from: date.AddDays(1)))));
    }
}
