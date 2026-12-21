using System.Net;
using System.Text;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Reports;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>受注残一覧（残のある明細だけ、ケースの換算、絞り込み、並びと小計、値引き、ページ、出力）の確認。</summary>
public class OrderBacklogTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private static readonly DateOnly Today = TimeProvider.System.Today();

    /// <summary>受注の明細1行の指定。商品コードが null なら品名の直接入力（手数料など）。</summary>
    private sealed record Spec(string? Product, decimal Quantity, decimal Price, string? Unit = null, decimal? Conversion = null, LineBehavior Behavior = LineBehavior.Normal);

    private async Task<int> CustomerAsync(string code)
    {
        var customer = new Customer { Code = code, Name = $"残の会社{code}", ClosingDayValues = [10, 20] };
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

    /// <summary>受注の明細（1行目）の受注残をすべて失注にする。</summary>
    private Task<int> LoseAsync(int orderId)
        => WithAsync(async sp =>
        {
            var orders = sp.GetRequiredService<SalesOrderService>();
            await orders.SetLostAsync(orderId, 1, false, (await orders.GetDetailAsync(orderId)).RowVersion);
            return 0;
        });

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
        Assert.StartsWith("受注日,受注番号,行,得意先コード,得意先名,商品コード,商品名,区分,希望納期,受注数量,出荷済,受注残,基準単位,受注の単位,換算数量,単価（受注の単位）,受注残金額（税抜）,備考", rows[0], StringComparison.Ordinal);
        Assert.Equal(102, rows.Length);

        var pdf = await client.GetByteArrayAsync(new Uri($"/OrderBacklog/Pdf?{Query}", UriKind.Relative));
        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/OrderBacklog/Csv?from=2030-02-01&to=2030-01-01", UriKind.Relative))).StatusCode);
        var anonymous = Factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.NotEqual(HttpStatusCode.OK, (await anonymous.GetAsync(new Uri("/OrderBacklog", UriKind.Relative))).StatusCode);
    }
}
