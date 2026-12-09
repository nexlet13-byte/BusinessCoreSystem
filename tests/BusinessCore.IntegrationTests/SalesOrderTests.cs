using System.Net;
using BusinessCore.Application.Abstractions;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;
using BusinessCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

public class SalesOrderTests(BusinessCoreWebFactory factory) : IClassFixture<BusinessCoreWebFactory>
{
    private static readonly decimal[] DebitAmounts = [2592m, 0m, 0m];
    private static readonly decimal[] CreditAmounts = [0m, 2400m, 192m];

    private async Task<HttpClient> ClientAsync(string userName = "sales@demo.local")
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync(userName);
        return client;
    }

    private async Task<T> QueryAsync<T>(Func<BusinessCoreDbContext, Task<T>> query)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>());
    }

    /// <summary>軽減税率（コーヒー豆 2,400円）と標準税率（フィルター 105円）が混ざった受注の入力。</summary>
    private async Task<Dictionary<string, string>> MixedOrderFormAsync()
    {
        var customerId = await QueryAsync(db => db.Customers.Where(c => c.Code == "C0002").Select(c => c.Id).SingleAsync());
        var beans = await QueryAsync(db => db.Products.Where(p => p.Code == "P-1001").Select(p => p.Id).SingleAsync());
        var filter = await QueryAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());

        return new Dictionary<string, string>
        {
            ["CustomerId"] = $"{customerId}",
            ["OrderDate"] = "2027-01-20",
            ["Lines[0].ProductId"] = $"{beans}",
            ["Lines[0].Quantity"] = "2",
            ["Lines[0].UnitPrice"] = "2400",
            ["Lines[1].ProductId"] = $"{filter}",
            ["Lines[1].Quantity"] = "3",
            ["Lines[1].UnitPrice"] = "105",
        };
    }

    private async Task<int> CreateOrderAsync(HttpClient client, DateTime? orderDate = null)
    {
        var (_, token) = await client.GetFormAsync("/SalesOrders/Create");
        var form = await MixedOrderFormAsync();
        if (orderDate is { } date)
        {
            form["OrderDate"] = date.ToString("yyyy-MM-dd");
        }

        var response = await client.PostFormAsync("/SalesOrders/Create", token, form);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!.ToString();
        return int.Parse(location[(location.LastIndexOf('/') + 1)..]);
    }

    private Task<SalesOrder> LoadAsync(int id)
        => QueryAsync(db => db.SalesOrders.AsNoTracking().Include(o => o.Lines).SingleAsync(o => o.Id == id));

    [Fact]
    public async Task 一覧は受注日が1ヵ月前から当日までを初期値にし番号の降順で表示する()
    {
        var client = await ClientAsync();
        var today = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, BusinessCalendar.Japan).Date;
        var older = await CreateOrderAsync(client, today.AddDays(-3));
        var newer = await CreateOrderAsync(client, today.AddDays(-10));
        var outOfRange = await CreateOrderAsync(client, today.AddMonths(-2));
        var olderNumber = (await LoadAsync(older)).OrderNumber;
        var newerNumber = (await LoadAsync(newer)).OrderNumber;
        var outNumber = (await LoadAsync(outOfRange)).OrderNumber;

        var html = await client.GetStringAsync("/SalesOrders");

        Assert.Contains($"value=\"{today.AddMonths(-1):yyyy-MM-dd}\"", html, StringComparison.Ordinal);
        Assert.Contains($"value=\"{today:yyyy-MM-dd}\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain(outNumber, html, StringComparison.Ordinal);
        // 受注日の新しい順ではなく、受注番号の降順。
        Assert.True(html.IndexOf(newerNumber, StringComparison.Ordinal) < html.IndexOf(olderNumber, StringComparison.Ordinal));

        // 日付を空にして検索すると、期間で絞らない。
        var all = await client.GetStringAsync("/SalesOrders?searched=true&from=&to=");
        Assert.Contains(outNumber, all, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 一覧は受注番号と得意先コードで絞り込める()
    {
        var client = await ClientAsync();
        var number = (await LoadAsync(await CreateOrderAsync(client))).OrderNumber;
        var link = $">{number}</a>";

        Assert.Contains(link, await client.GetStringAsync($"/SalesOrders?searched=true&orderNumber={number.ToLowerInvariant()}"), StringComparison.Ordinal);
        Assert.Contains(link, await client.GetStringAsync($"/SalesOrders?searched=true&orderNumber={number}&customerCode=c0002"), StringComparison.Ordinal);
        Assert.DoesNotContain(link, await client.GetStringAsync($"/SalesOrders?searched=true&orderNumber={number}&customerCode=C0001"), StringComparison.Ordinal);

        var found = await client.GetStringAsync($"/Lookup/Search?type=salesOrder&keyword={number}");
        Assert.Contains($"\"code\":\"{number}\"", found, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 担当者はログインユーザーの社員になり部署は受注した時点で保存する()
    {
        var client = await ClientAsync();
        var id = await CreateOrderAsync(client);
        var saved = await LoadAsync(id);
        var me = await QueryAsync(db => db.Employees.AsNoTracking().SingleAsync(e => e.UserName == "sales@demo.local"));

        Assert.Equal(me.Id, saved.StaffEmployeeId);
        Assert.Equal(me.DepartmentId, saved.DepartmentId);
        // 画面のように担当者を指定して登録しても受け付ける。
        var other = await QueryAsync(db => db.Employees.AsNoTracking().SingleAsync(e => e.UserName == "admin@demo.local"));
        var (_, token) = await client.GetFormAsync("/SalesOrders/Create");
        var form = await MixedOrderFormAsync();
        form["StaffEmployeeId"] = $"{other.Id}";
        var response = await client.PostFormAsync("/SalesOrders/Create", token, form);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        var html = await client.GetStringAsync($"/SalesOrders/Details/{id}");
        Assert.Contains("営業部", System.Net.WebUtility.HtmlDecode(html), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 納入先はマスタの内容か直送先の入力を受注に保存し一覧で検索できる()
    {
        var client = await ClientAsync();
        var customerId = await QueryAsync(db => db.Customers.Where(c => c.Code == "C0002").Select(c => c.Id).SingleAsync());
        var (_, masterToken) = await client.GetFormAsync("/DeliveryDestinations/Create");
        var created = await client.PostFormAsync("/DeliveryDestinations/Create", masterToken, new Dictionary<string, string>
        {
            ["CustomerId"] = $"{customerId}",
            ["Code"] = "d01",
            ["Name"] = "北倉庫",
            ["Address"] = "架空市1-1",
            ["IsActive"] = "true",
        });
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        var destinationId = await QueryAsync(db => db.DeliveryDestinations.Where(d => d.Code == "D01").Select(d => d.Id).SingleAsync());
        Assert.Contains("\"code\":\"D01\"", await client.GetStringAsync($"/Lookup/ByCode?type=destination&code=d01&parentId={customerId}"), StringComparison.Ordinal);

        var (_, token) = await client.GetFormAsync("/SalesOrders/Create");
        var form = await MixedOrderFormAsync();
        form["DeliveryDestinationId"] = $"{destinationId}";
        var fromMaster = await client.PostFormAsync("/SalesOrders/Create", token, form);
        Assert.Equal(HttpStatusCode.Redirect, fromMaster.StatusCode);

        var direct = await MixedOrderFormAsync();
        direct["DeliveryName"] = "展示会場（直送）";
        Assert.Equal(HttpStatusCode.Redirect, (await client.PostFormAsync("/SalesOrders/Create", token, direct)).StatusCode);

        // ほかの得意先の納入先は使えない。
        var wrong = await MixedOrderFormAsync();
        wrong["CustomerId"] = $"{await QueryAsync(db => db.Customers.Where(c => c.Code == "C0001").Select(c => c.Id).SingleAsync())}";
        wrong["DeliveryDestinationId"] = $"{destinationId}";
        var rejected = await client.PostFormAsync("/SalesOrders/Create", token, wrong);
        Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);

        var saved = await QueryAsync(db => db.SalesOrders.AsNoTracking().SingleAsync(o => o.DeliveryDestinationId == destinationId));
        Assert.Equal("北倉庫", saved.DeliveryName);
        Assert.Equal("架空市1-1", saved.DeliveryAddress);

        var list = System.Net.WebUtility.HtmlDecode(await client.GetStringAsync(
            "/SalesOrders?searched=true&deliveryName=" + Uri.EscapeDataString("北倉庫")));
        Assert.Contains($">{saved.OrderNumber}</a>", list, StringComparison.Ordinal);
        Assert.DoesNotContain("展示会場", list, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 分割出荷して計上すると仕訳ができ赤伝で受注残に戻る()
    {
        var client = await ClientAsync();
        var orderId = await CreateOrderAsync(client);

        // 1回目：コーヒー豆だけを1袋出荷（出荷基準なので出荷日に計上）。
        var first = await ShipAsync(client, orderId, "1", "0");
        Assert.Equal(SalesOrderStatus.PartiallyShipped, (await LoadAsync(orderId)).Status);
        var slip = await SlipAsync(first);
        Assert.Equal(SalesSlipStatus.Posted, slip.Status);
        Assert.Equal((2400m, 192m), (slip.AmountExcludingTax, slip.TaxAmount));
        Assert.Equal(DebitAmounts, slip.JournalEntry!.Lines.OrderBy(l => l.LineNo).Select(l => l.Debit));
        Assert.Equal(CreditAmounts, slip.JournalEntry.Lines.OrderBy(l => l.LineNo).Select(l => l.Credit));

        // 2回目：残りを全部出荷。受注残を超える出荷はできない。
        var tooMany = await PostShipmentAsync(client, orderId, "2", "3");
        Assert.Equal(HttpStatusCode.OK, tooMany.StatusCode);
        Assert.Contains("受注残", await tooMany.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(SalesOrderStatus.PartiallyShipped, (await LoadAsync(orderId)).Status);
        await ShipAsync(client, orderId, "1", "3");
        Assert.Equal(SalesOrderStatus.Shipped, (await LoadAsync(orderId)).Status);

        // 1回目を赤伝で取り消すと、受注残が戻り、仕訳はマイナスで打ち消される。
        var (html, token) = await client.GetFormAsync($"/SalesSlips/Details/{first}");
        var reversed = await client.PostFormAsync($"/SalesSlips/Reverse/{first}", token, new Dictionary<string, string>
        {
            ["date"] = "2027-01-25",
            ["rowVersion"] = RowVersionValue(html),
        });
        Assert.Equal(HttpStatusCode.Redirect, reversed.StatusCode);
        var location = reversed.Headers.Location!.ToString();
        var red = await SlipAsync(int.Parse(location[(location.LastIndexOf('/') + 1)..]));
        Assert.Equal(first, red.ReversalOfId);
        Assert.Equal(-2592m, red.JournalEntry!.Lines.Sum(l => l.Debit));
        var order = await LoadAsync(orderId);
        Assert.Equal(SalesOrderStatus.PartiallyShipped, order.Status);
        Assert.Equal(1m, order.Lines.Single(l => l.LineNo == 1).ShippedQuantity);
        Assert.Equal(SalesSlipStatus.Reversed, (await SlipAsync(first)).Status);

        var journals = System.Net.WebUtility.HtmlDecode(await client.GetStringAsync("/Journals?searched=true&from=&to="));
        Assert.Contains(red.JournalEntry.EntryNumber, journals, StringComparison.Ordinal);
        Assert.Contains("仮受消費税", journals, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 検収基準の得意先は検収したときに売上を計上する()
    {
        var client = await ClientAsync();
        var customerId = await QueryAsync(db => db.Customers.Where(c => c.Code == "C0003").Select(c => c.Id).SingleAsync());
        var (_, token) = await client.GetFormAsync("/SalesOrders/Create");
        var form = await MixedOrderFormAsync();
        form["CustomerId"] = $"{customerId}";
        var created = await client.PostFormAsync("/SalesOrders/Create", token, form);
        var location = created.Headers.Location!.ToString();
        var orderId = int.Parse(location[(location.LastIndexOf('/') + 1)..]);

        var slipId = await ShipAsync(client, orderId, "2", "3");
        var shipped = await SlipAsync(slipId);
        Assert.Equal(SalesSlipStatus.AwaitingAcceptance, shipped.Status);
        Assert.Null(shipped.JournalEntry);

        var (html, acceptToken) = await client.GetFormAsync($"/SalesSlips/Details/{slipId}");
        var accepted = await client.PostFormAsync($"/SalesSlips/Accept/{slipId}", acceptToken, new Dictionary<string, string>
        {
            ["date"] = "2027-01-30",
            ["rowVersion"] = RowVersionValue(html),
        });

        Assert.Equal(HttpStatusCode.Redirect, accepted.StatusCode);
        var posted = await SlipAsync(slipId);
        Assert.Equal((SalesSlipStatus.Posted, new DateOnly(2027, 1, 30)), (posted.Status, posted.SalesDate!.Value));
        Assert.Equal(new DateOnly(2027, 1, 30), posted.JournalEntry!.EntryDate);
    }

    [Fact]
    public async Task 画面を開いた後に受注の出荷が進んでいたら二重に出荷しない()
    {
        var client = await ClientAsync();
        var orderId = await CreateOrderAsync(client);
        var (html, token) = await client.GetFormAsync($"/SalesSlips/Create?orderId={orderId}");
        var stale = ShipmentForm(orderId, "1", "0", OrderRowVersionOf(html));

        await ShipAsync(client, orderId, "1", "0");
        var response = await client.PostFormAsync("/SalesSlips/Create", token, stale);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("他のユーザーが先に更新しました。", System.Net.WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        Assert.Equal(1m, (await LoadAsync(orderId)).Lines.Single(l => l.LineNo == 1).ShippedQuantity);
    }

    [Fact]
    public async Task 経理は出荷の登録ができない()
    {
        var client = await ClientAsync("accounting@demo.local");

        var response = await client.GetAsync(new Uri("/SalesSlips/Create", UriKind.Relative));

        Assert.Contains("AccessDenied", response.Headers.Location!.ToString(), StringComparison.Ordinal);
    }

    private static string RowVersionValue(string html)
        => System.Net.WebUtility.HtmlDecode(
            System.Text.RegularExpressions.Regex.Match(html, "name=\"rowVersion\" value=\"([^\"]+)\"").Groups[1].Value);

    private static string OrderRowVersionOf(string html)
        => System.Net.WebUtility.HtmlDecode(
            System.Text.RegularExpressions.Regex.Match(html, "name=\"OrderRowVersion\" value=\"([^\"]+)\"").Groups[1].Value);

    private static Dictionary<string, string> ShipmentForm(int orderId, string first, string second, string rowVersion) => new()
    {
        ["OrderId"] = $"{orderId}",
        ["ShipmentDate"] = "2027-01-22",
        ["OrderRowVersion"] = rowVersion,
        ["Lines[0].OrderLineNo"] = "1",
        ["Lines[0].Quantity"] = first,
        ["Lines[1].OrderLineNo"] = "2",
        ["Lines[1].Quantity"] = second,
    };

    private static async Task<HttpResponseMessage> PostShipmentAsync(HttpClient client, int orderId, string first, string second)
    {
        var (html, token) = await client.GetFormAsync($"/SalesSlips/Create?orderId={orderId}");
        return await client.PostFormAsync("/SalesSlips/Create", token, ShipmentForm(orderId, first, second, OrderRowVersionOf(html)));
    }

    private static async Task<int> ShipAsync(HttpClient client, int orderId, string first, string second)
    {
        var response = await PostShipmentAsync(client, orderId, first, second);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!.ToString();
        return int.Parse(location[(location.LastIndexOf('/') + 1)..]);
    }

    private Task<SalesSlip> SlipAsync(int id)
        => QueryAsync(db => db.SalesSlips.AsNoTracking().Include(s => s.Lines).Include(s => s.JournalEntry!).ThenInclude(j => j.Lines)
            .SingleAsync(s => s.Id == id));

    [Fact]
    public async Task 値引きと諸口の行を登録し受注残を失注にできる()
    {
        var client = await ClientAsync();
        var discount = await QueryAsync(db => db.LineCategories.Where(c => c.SlipKind == BusinessCore.Domain.Masters.SlipKind.SalesOrder && c.Code == "02").Select(c => c.Id).SingleAsync());
        var misc = await QueryAsync(db => db.LineCategories.Where(c => c.SlipKind == BusinessCore.Domain.Masters.SlipKind.SalesOrder && c.Code == "05").Select(c => c.Id).SingleAsync());
        var (_, token) = await client.GetFormAsync("/SalesOrders/Create");
        var form = await MixedOrderFormAsync();
        form["Lines[2].LineCategoryId"] = $"{discount}";
        form["Lines[2].ProductName"] = "値引き";
        form["Lines[2].Quantity"] = "1";
        form["Lines[2].UnitPrice"] = "100";
        form["Lines[2].TaxCategory"] = "1";
        form["Lines[3].LineCategoryId"] = $"{misc}";
        form["Lines[3].ProductName"] = "特注の箱";
        form["Lines[3].Unit"] = "個";
        form["Lines[3].Quantity"] = "2";
        form["Lines[3].UnitPrice"] = "500";
        form["Lines[3].TaxCategory"] = "1";

        var response = await client.PostFormAsync("/SalesOrders/Create", token, form);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!.ToString();
        var id = int.Parse(location[(location.LastIndexOf('/') + 1)..]);
        var saved = await LoadAsync(id);
        Assert.Equal(new[] { 4800m, 315m, -100m, 1000m }, saved.Lines.OrderBy(l => l.LineNo).Select(l => l.Amount).ToArray());
        Assert.Equal("特注の箱", saved.Lines.Single(l => l.LineNo == 4).ProductName);

        var (html, detailToken) = await client.GetFormAsync($"/SalesOrders/Details/{id}");
        var lost = await client.PostFormAsync($"/SalesOrders/Lose/{id}", detailToken, new Dictionary<string, string>
        {
            ["lineNo"] = "1",
            ["restore"] = "false",
            ["rowVersion"] = RowVersionValue(html),
        });
        Assert.Equal(HttpStatusCode.Redirect, lost.StatusCode);
        Assert.Equal(2m, (await LoadAsync(id)).Lines.Single(l => l.LineNo == 1).LostQuantity);
    }

    [Fact]
    public async Task 受注なしの直接売上で返品と金額の変更を計上できる()
    {
        var client = await ClientAsync();
        var customerId = await QueryAsync(db => db.Customers.Where(c => c.Code == "C0002").Select(c => c.Id).SingleAsync());
        var filter = await QueryAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());
        var returned = await QueryAsync(db => db.LineCategories
            .Where(c => c.SlipKind == BusinessCore.Domain.Masters.SlipKind.Sales && c.Code == "02")
            .Select(c => c.Id).SingleAsync());
        var (_, token) = await client.GetFormAsync("/SalesSlips/Direct");

        var response = await client.PostFormAsync("/SalesSlips/Direct", token, new Dictionary<string, string>
        {
            ["CustomerId"] = $"{customerId}",
            ["SalesDate"] = "2027-01-25",
            ["Lines[0].ProductId"] = $"{filter}",
            ["Lines[0].Quantity"] = "10",
            ["Lines[0].UnitPrice"] = "105",
            ["Lines[0].Amount"] = "1000",
            ["Lines[1].LineCategoryId"] = $"{returned}",
            ["Lines[1].ProductId"] = $"{filter}",
            ["Lines[1].Quantity"] = "2",
            ["Lines[1].UnitPrice"] = "105",
        });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!.ToString();
        var slip = await SlipAsync(int.Parse(location[(location.LastIndexOf('/') + 1)..]));
        Assert.Null(slip.SalesOrderId);
        Assert.Equal((790m, 79m, SalesSlipStatus.Posted), (slip.AmountExcludingTax, slip.TaxAmount, slip.Status));
        Assert.Equal("返品", slip.Lines.Single(l => l.LineNo == 2).CategoryName);
        Assert.Equal(869m, slip.JournalEntry!.Lines.Sum(l => l.Debit));
        var list = System.Net.WebUtility.HtmlDecode(await client.GetStringAsync("/SalesSlips?searched=true"));
        Assert.Contains("直接売上", list, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 受注を登録すると番号が振られ税区分と金額が明細に保存される()
    {
        var client = await ClientAsync();

        var first = await LoadAsync(await CreateOrderAsync(client));
        var second = await LoadAsync(await CreateOrderAsync(client));

        Assert.Matches("^SO\\d{6}$", first.OrderNumber);
        Assert.NotEqual(first.OrderNumber, second.OrderNumber);
        Assert.Equal(SalesOrderStatus.Ordered, first.Status);
        var lines = first.Lines.OrderBy(l => l.LineNo).ToList();
        Assert.Equal((TaxCategory.Reduced, 4_800m), (lines[0].TaxCategory, lines[0].Amount));
        Assert.Equal((TaxCategory.Standard, 315m), (lines[1].TaxCategory, lines[1].Amount));
    }

    [Fact]
    public async Task 受注の詳細に税率ごとの金額と消費税の見込を表示する()
    {
        var client = await ClientAsync();
        var id = await CreateOrderAsync(client);

        var html = await client.GetStringAsync(new Uri($"/SalesOrders/Details/{id}", UriKind.Relative));

        // 8%対象 4,800円 → 384円、10%対象 315円 → 31円（31.5を切り捨て）
        Assert.Contains("消費税 384 円", html, StringComparison.Ordinal);
        Assert.Contains("消費税 31 円", html, StringComparison.Ordinal);
        Assert.Contains("5,530 円", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 単価の小数第3位が丸められずに保存される()
    {
        var client = await ClientAsync();
        var (_, token) = await client.GetFormAsync("/SalesOrders/Create");
        var form = await MixedOrderFormAsync();
        form["Lines[0].UnitPrice"] = "12.345";

        var response = await client.PostFormAsync("/SalesOrders/Create", token, form);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.True(await QueryAsync(db => db.SalesOrders.AnyAsync(o => o.Lines.Any(l => l.UnitPrice == 12.345m))));
    }

    [Fact]
    public async Task 何も入力していない行は取り除いて登録する()
    {
        var client = await ClientAsync();
        var (_, token) = await client.GetFormAsync("/SalesOrders/Create");
        var form = await MixedOrderFormAsync();
        form["Lines[2].ProductId"] = string.Empty;
        form["Lines[2].Quantity"] = string.Empty;
        form["Lines[2].UnitPrice"] = string.Empty;

        var response = await client.PostFormAsync("/SalesOrders/Create", token, form);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!.ToString();
        var saved = await LoadAsync(int.Parse(location[(location.LastIndexOf('/') + 1)..]));
        Assert.Equal(2, saved.Lines.Count);
    }

    [Fact]
    public async Task 入力途中の行があると登録できない()
    {
        var client = await ClientAsync();
        var (_, token) = await client.GetFormAsync("/SalesOrders/Create");
        var form = await MixedOrderFormAsync();
        form["Lines[2].Quantity"] = "1";

        var response = await client.PostFormAsync("/SalesOrders/Create", token, form);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("商品を選択してください。", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 合計のプレビューは入力が済んだ行だけを計算する()
    {
        var client = await ClientAsync();
        var (_, token) = await client.GetFormAsync("/SalesOrders/Create");
        var form = await MixedOrderFormAsync();
        form["Lines[1].Quantity"] = string.Empty;

        var response = await client.PostFormAsync("/SalesOrders/PreviewTotals", token, form);
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("5,184 円", html, StringComparison.Ordinal);
        Assert.DoesNotContain("10% 対象", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("P-1001")]
    [InlineData("p-1001")]
    [InlineData("Ｐ－１００１")] // 全角で入力しても一致する
    public async Task 商品コードから単価と税率を返す(string code)
    {
        var client = await ClientAsync();

        var json = await client.GetStringAsync(new Uri($"/Lookup/ByCode?type=product&code={Uri.EscapeDataString(code)}", UriKind.Relative));

        Assert.Contains("\"code\":\"P-1001\"", json, StringComparison.Ordinal);
        Assert.Contains("\"unitPrice\":2400", json, StringComparison.Ordinal);
        Assert.Contains("\"taxLabel\":", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 無効なマスタと存在しないコードは選べない()
    {
        var client = await ClientAsync();
        await QueryAsync(async db =>
        {
            db.Customers.Add(new Domain.Masters.Customer { Code = "Z-OFF", Name = "取引停止の得意先", IsActive = false });
            return await db.SaveChangesAsync();
        });

        var inactive = await client.GetAsync(new Uri("/Lookup/ByCode?type=customer&code=Z-OFF", UriKind.Relative));
        var missing = await client.GetAsync(new Uri("/Lookup/ByCode?type=product&code=NONE", UriKind.Relative));
        var search = await client.GetStringAsync(new Uri("/Lookup/Search?type=customer&keyword=Z-OFF", UriKind.Relative));

        Assert.Equal(HttpStatusCode.NotFound, inactive.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Contains("\"totalCount\":0", search, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 明細の数量を変更でき古い画面からの変更は拒否する()
    {
        var client = await ClientAsync();
        var id = await CreateOrderAsync(client);
        var (html, token) = await client.GetFormAsync($"/SalesOrders/Edit/{id}");
        var rowVersion = WebClientExtensions.RowVersionOf(html);

        // 明細の数量だけを変えても、受注の行バージョンが進むことを確認する。
        var form = await MixedOrderFormAsync();
        form["Lines[0].Quantity"] = "5";
        form["RowVersion"] = rowVersion;
        var first = await client.PostFormAsync($"/SalesOrders/Edit/{id}", token, form);

        form["Lines[0].Quantity"] = "9";
        var second = await client.PostFormAsync($"/SalesOrders/Edit/{id}", token, form);

        Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);
        Assert.Contains("他のユーザーが先に更新しました。", await second.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        var saved = await LoadAsync(id);
        Assert.Equal(5m, saved.Lines.Single(l => l.LineNo == 1).Quantity);
    }

    [Fact]
    public async Task 明細を減らして変更できる()
    {
        var client = await ClientAsync();
        var id = await CreateOrderAsync(client);
        var (html, token) = await client.GetFormAsync($"/SalesOrders/Edit/{id}");
        var form = await MixedOrderFormAsync();
        form.Remove("Lines[1].ProductId");
        form.Remove("Lines[1].Quantity");
        form.Remove("Lines[1].UnitPrice");
        form["RowVersion"] = WebClientExtensions.RowVersionOf(html);

        var response = await client.PostFormAsync($"/SalesOrders/Edit/{id}", token, form);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Single((await LoadAsync(id)).Lines);
    }

    [Fact]
    public async Task 取り消した受注は変更できない()
    {
        var client = await ClientAsync();
        var id = await CreateOrderAsync(client);
        var (html, token) = await client.GetFormAsync($"/SalesOrders/Details/{id}");

        var cancel = await client.PostFormAsync($"/SalesOrders/Cancel/{id}", token,
            new Dictionary<string, string> { ["rowVersion"] = HiddenValue(html, "rowVersion") });
        var edit = await client.GetAsync(new Uri($"/SalesOrders/Edit/{id}", UriKind.Relative));

        Assert.Equal(HttpStatusCode.Redirect, cancel.StatusCode);
        Assert.Equal(SalesOrderStatus.Cancelled, (await LoadAsync(id)).Status);
        Assert.Equal(HttpStatusCode.Redirect, edit.StatusCode);
    }

    [Fact]
    public async Task 経理は受注を照会できるが登録はできない()
    {
        var client = await ClientAsync("accounting@demo.local");

        var index = await client.GetAsync(new Uri("/SalesOrders", UriKind.Relative));
        var create = await client.GetAsync(new Uri("/SalesOrders/Create", UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, index.StatusCode);
        Assert.StartsWith("/Account/AccessDenied", create.Headers.Location?.PathAndQuery, StringComparison.Ordinal);
    }

    private static string HiddenValue(string html, string name)
    {
        var marker = $"name=\"{name}\" value=\"";
        var start = html.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        return WebUtility.HtmlDecode(html[start..html.IndexOf('"', start)]);
    }
}
