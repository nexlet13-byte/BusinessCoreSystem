using System.Net;
using System.Text.RegularExpressions;
using BusinessCore.Application.Billing;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>売上伝票の入金予定日（入力画面の見込みと、詳細画面の見込み・確定）の確認。20日締め・翌月末払い（休日は翌営業日）の得意先で確かめる。</summary>
public class SlipDueDateTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private async Task<HttpClient> ClientAsync()
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("admin@demo.local");
        return client;
    }

    private async Task<Customer> CustomerAsync(Customer customer)
    {
        await DbAsync(async db =>
        {
            db.Customers.Add(customer);
            return await db.SaveChangesAsync();
        });
        return customer;
    }

    /// <summary>入力画面の見込み（HTML）を取得する。</summary>
    private static async Task<string> ForecastAsync(HttpClient client, int customerId, string query)
        => Normalize(await client.GetStringAsync($"/Lookup/DueDate?customerId={customerId}&{query}"));

    private static string Normalize(string html) => WebUtility.HtmlDecode(Regex.Replace(html, @"\s+", " "));

    [Fact]
    public async Task 入力中の見込みは請求日が属する締日と支払条件で決まる()
    {
        var client = await ClientAsync();
        var customer = await CustomerAsync(new Customer { Code = "T-DD1", Name = "予定日の会社", ClosingDayValues = [20] });

        // 20日以前の売上は当月20日締め → 翌月末（2/28 は日曜なので 3/1）。21日以降は翌月20日締め → 3/31。
        Assert.Contains("<strong>2027/03/01</strong>", await ForecastAsync(client, customer.Id, "direct=true&salesDate=2027-01-20"), StringComparison.Ordinal);
        Assert.Contains("<strong>2027/03/31</strong>", await ForecastAsync(client, customer.Id, "direct=true&salesDate=2027-01-21"), StringComparison.Ordinal);

        // 請求日を計上日より後にすれば、請求日で決まる。計上日より前にしても、計上日で決まる。
        Assert.Contains("<strong>2027/03/31</strong>", await ForecastAsync(client, customer.Id, "direct=true&salesDate=2027-01-10&billingDate=2027-01-25"), StringComparison.Ordinal);
        Assert.Contains("<strong>2027/03/31</strong>", await ForecastAsync(client, customer.Id, "direct=true&salesDate=2027-01-25&billingDate=2027-01-10"), StringComparison.Ordinal);

        // 出荷の入力は、出荷基準なら出荷日が計上日。日付がそろうまでは何も出さない。
        Assert.Contains("<strong>2027/03/01</strong>", await ForecastAsync(client, customer.Id, "shipmentDate=2027-01-15"), StringComparison.Ordinal);
        Assert.DoesNotContain("data-due-forecast", await ForecastAsync(client, customer.Id, "billingDate="), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 売上日基準は起票日_納品基準は納品日で計上日を見込む()
    {
        var client = await ClientAsync();
        var bySalesDate = await CustomerAsync(new Customer
        {
            Code = "T-DD6", Name = "売上日基準の会社", ClosingDayValues = [20], RevenueRecognitionBasis = RevenueRecognitionBasis.SalesDate,
        });
        var byDelivery = await CustomerAsync(new Customer
        {
            Code = "T-DD7", Name = "納品基準の会社", ClosingDayValues = [20], RevenueRecognitionBasis = RevenueRecognitionBasis.Delivery,
        });

        // 売上日基準は、出荷日ではなく起票日（1/25 → 2/20 締め → 3/31）。
        Assert.Contains(
            "<strong>2027/03/31</strong>", await ForecastAsync(client, bySalesDate.Id, "shipmentDate=2027-01-10&issueDate=2027-01-25"), StringComparison.Ordinal);
        // 納品基準は、出荷日ではなく納品日（納品日が空なら出荷日）。
        Assert.Contains(
            "<strong>2027/03/31</strong>", await ForecastAsync(client, byDelivery.Id, "shipmentDate=2027-01-10&deliveryDate=2027-01-25"), StringComparison.Ordinal);
        Assert.Contains("<strong>2027/03/01</strong>", await ForecastAsync(client, byDelivery.Id, "shipmentDate=2027-01-10"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 都度締めは請求書の発行と同じく入金日より前にはならない()
    {
        var client = await ClientAsync();
        var customer = await CustomerAsync(new Customer { Code = "T-DD8", Name = "都度締めの会社", ClosingType = ClosingType.PerTransaction });

        // 都度締めは、請求日そのものが締日（1/25 → 翌月末 2/28 は日曜なので 3/1）。
        Assert.Contains("<strong>2027/03/01</strong>", await ForecastAsync(client, customer.Id, "direct=true&salesDate=2027-01-25"), StringComparison.Ordinal);

        // まだ請求書に載せていない入金が2/10にあれば、請求日はその日以降になる（2/10 → 翌月末 3/31）。
        var categoryId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Receipt && c.Behavior == LineBehavior.BankTransfer).Select(c => c.Id).FirstAsync());
        var bankAccountId = await BankAccountIdAsync();
        await WithAsync(sp => sp.GetRequiredService<ReceiptService>().CreateAsync(new ReceiptInput
        {
            CustomerId = customer.Id,
            ReceiptDate = new(2027, 2, 10),
            Lines = [new ReceiptLineInput { LineCategoryId = categoryId, Amount = 100, BankAccountId = bankAccountId }],
        }));
        Assert.Contains("<strong>2027/03/31</strong>", await ForecastAsync(client, customer.Id, "direct=true&salesDate=2027-01-25"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 直接売上は売上日がなければ何も出さず_極端な日付は受け付けない()
    {
        var client = await ClientAsync();
        var customer = await CustomerAsync(new Customer
        {
            Code = "T-DD9", Name = "直接売上の会社", ClosingDayValues = [20], RevenueRecognitionBasis = RevenueRecognitionBasis.Acceptance,
        });

        // 検収基準の得意先でも、直接売上は売上日で計上するので、検収の文は出ない。売上日がなければ何も出さない。
        var empty = await ForecastAsync(client, customer.Id, "direct=true&billingDate=2027-01-25");
        Assert.DoesNotContain("data-due-forecast", empty, StringComparison.Ordinal);
        Assert.Contains("<strong>2027/03/01</strong>", await ForecastAsync(client, customer.Id, "direct=true&salesDate=2027-01-20"), StringComparison.Ordinal);

        var tooFar = await client.GetAsync(new Uri($"/Lookup/DueDate?customerId={customer.Id}&direct=true&salesDate=9999-12-25", UriKind.Relative));
        Assert.Equal(HttpStatusCode.BadRequest, tooFar.StatusCode);
    }

    [Fact]
    public async Task 検収基準は検収まで決まらず請求先を持つ得意先は請求先の条件で求める()
    {
        var client = await ClientAsync();
        var acceptance = await CustomerAsync(new Customer
        {
            Code = "T-DD2", Name = "検収基準の会社", ClosingDayValues = [20], RevenueRecognitionBasis = RevenueRecognitionBasis.Acceptance,
        });

        var pending = await ForecastAsync(client, acceptance.Id, "shipmentDate=2027-01-15");
        Assert.Contains("検収を登録すると決まります", pending, StringComparison.Ordinal);
        Assert.DoesNotContain("data-due-forecast=\"date\"", pending, StringComparison.Ordinal);
        // 請求日を指定していれば見込みを出す。ただし、検収が遅れると変わる。
        var withBilling = await ForecastAsync(client, acceptance.Id, "shipmentDate=2027-01-15&billingDate=2027-01-25");
        Assert.Contains("<strong>2027/03/31</strong>", withBilling, StringComparison.Ordinal);
        Assert.Contains("検収が遅れると", withBilling, StringComparison.Ordinal);

        // 請求先（末日締め）を持つ支店は、請求先の条件：1/25 は 1/31 締め → 翌月末（2/28 は日曜なので 3/1）。支店自身の20日締めなら 3/31。
        var parent = await CustomerAsync(new Customer { Code = "T-DD3", Name = "請求先の本社", ClosingDayValues = [ClosingDay.EndOfMonthValue] });
        var child = await CustomerAsync(new Customer { Code = "T-DD4", Name = "支店", ClosingDayValues = [20], BillingCustomerId = parent.Id });
        Assert.Contains("<strong>2027/03/01</strong>", await ForecastAsync(client, child.Id, "direct=true&salesDate=2027-01-25"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 詳細画面は未請求なら見込み_請求書の発行後は確定した入金予定日と請求書を出す()
    {
        var client = await ClientAsync();
        var customer = await CustomerAsync(new Customer { Code = "T-DD5", Name = "詳細の会社", ClosingDayValues = [20] });
        var productId = await DbAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());
        var (_, orderToken) = await client.GetFormAsync("/SalesOrders/Create");
        await client.PostFormAsync("/SalesOrders/Create", orderToken, new Dictionary<string, string>
        {
            ["CustomerId"] = $"{customer.Id}", ["OrderDate"] = "2027-01-10",
            ["Lines[0].ProductId"] = $"{productId}", ["Lines[0].Quantity"] = "1", ["Lines[0].UnitPrice"] = "105",
        });
        var orderId = await DbAsync(db => db.SalesOrders.Where(o => o.CustomerId == customer.Id).Select(o => o.Id).SingleAsync());
        var (shipHtml, shipToken) = await client.GetFormAsync($"/SalesSlips/Create?orderId={orderId}");
        await client.PostFormAsync("/SalesSlips/Create", shipToken, new Dictionary<string, string>
        {
            ["OrderId"] = $"{orderId}", ["ShipmentDate"] = "2027-01-10",
            ["OrderRowVersion"] = WebUtility.HtmlDecode(Regex.Match(shipHtml, "name=\"OrderRowVersion\" value=\"([^\"]+)\"").Groups[1].Value),
            ["Lines[0].OrderLineNo"] = "1", ["Lines[0].Quantity"] = "1",
        });
        var slipId = await DbAsync(db => db.SalesSlips.Where(s => s.CustomerId == customer.Id).Select(s => s.Id).SingleAsync());

        var before = WebUtility.HtmlDecode(await client.GetStringAsync($"/SalesSlips/Details/{slipId}"));
        Assert.Contains("data-due-date=\"forecast\"", before, StringComparison.Ordinal);
        Assert.Contains("2027/03/01", before, StringComparison.Ordinal);

        // すでに請求済みの締日（1/20）以前の請求日の伝票は、次の締めに載る。ここでは締めたあとの確定を確かめる。
        var (_, closeToken) = await client.GetFormAsync("/Receipts/Create");
        await client.PostAsync(new Uri("/Invoices/Close", UriKind.Relative), new FormUrlEncodedContent(
        [
            new("__RequestVerificationToken", closeToken), new("closingDate", "2027-01-20"), new("customerIds", $"{customer.Id}"),
        ]));
        var invoice = await DbAsync(db => db.Invoices.SingleAsync(i => i.CustomerId == customer.Id));
        var after = WebUtility.HtmlDecode(await client.GetStringAsync($"/SalesSlips/Details/{slipId}"));
        Assert.Contains("data-due-date=\"confirmed\"", after, StringComparison.Ordinal);
        Assert.Contains(invoice.InvoiceNumber, after, StringComparison.Ordinal);
        Assert.Contains(invoice.DueDate.ToString("yyyy/MM/dd"), after, StringComparison.Ordinal);

        // 請求済みの締日以前の請求日で見込むと、次の締め（2/20 → 3/31）になる。
        Assert.Contains("<strong>2027/03/31</strong>", await ForecastAsync(client, customer.Id, "direct=true&salesDate=2027-01-10"), StringComparison.Ordinal);
    }
}
