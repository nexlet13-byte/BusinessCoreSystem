using System.Net;
using System.Text.RegularExpressions;
using BusinessCore.Application.Billing;
using BusinessCore.Domain.Tax;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>全体レビュー（締めと請求日）の指摘を固定するテスト。</summary>
public class ClosingReviewTests(BusinessCoreWebFactory factory) : IClassFixture<BusinessCoreWebFactory>
{
    private async Task<HttpClient> ClientAsync()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("admin@demo.local");
        return client;
    }

    private async Task<T> DbAsync<T>(Func<BusinessCoreDbContext, Task<T>> query)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>());
    }

    private static int IdFrom(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!.ToString();
        return int.Parse(location[(location.LastIndexOf('/') + 1)..]);
    }

    private static string ValueOf(string html, string name)
        => WebUtility.HtmlDecode(Regex.Match(html, $"name=\"{name}\" value=\"([^\"]+)\"").Groups[1].Value);

    private async Task<Customer> CustomerAsync(Customer customer)
    {
        await DbAsync(async db =>
        {
            db.Customers.Add(customer);
            return await db.SaveChangesAsync();
        });
        return customer;
    }

    /// <summary>105円（10%）を1個受注して出荷し、伝票の Id を返す。</summary>
    private async Task<int> ShipAsync(HttpClient client, Customer customer, string date, string? billingDate = null)
    {
        var productId = await DbAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());
        var (_, token) = await client.GetFormAsync("/SalesOrders/Create");
        var orderId = IdFrom(await client.PostFormAsync("/SalesOrders/Create", token, new Dictionary<string, string>
        {
            ["CustomerId"] = $"{customer.Id}",
            ["OrderDate"] = date,
            ["Lines[0].ProductId"] = $"{productId}",
            ["Lines[0].Quantity"] = "1",
            ["Lines[0].UnitPrice"] = "105",
        }));
        var (html, shipToken) = await client.GetFormAsync($"/SalesSlips/Create?orderId={orderId}");
        var fields = new Dictionary<string, string>
        {
            ["OrderId"] = $"{orderId}",
            ["ShipmentDate"] = date,
            ["OrderRowVersion"] = ValueOf(html, "OrderRowVersion"),
            ["Lines[0].OrderLineNo"] = "1",
            ["Lines[0].Quantity"] = "1",
        };
        if (billingDate is not null)
        {
            fields["BillingDate"] = billingDate;
        }

        return IdFrom(await client.PostFormAsync("/SalesSlips/Create", shipToken, fields));
    }

    private static async Task<HttpResponseMessage> CloseAsync(HttpClient client, string date, params int[] customerIds)
    {
        var (_, token) = await client.GetFormAsync("/Receipts/Create");
        var fields = new List<KeyValuePair<string, string>> { new("__RequestVerificationToken", token), new("closingDate", date) };
        fields.AddRange(customerIds.Select(id => new KeyValuePair<string, string>("customerIds", $"{id}")));
        return await client.PostAsync(new Uri("/Invoices/Close", UriKind.Relative), new FormUrlEncodedContent(fields));
    }

    private Task<int> InvoiceCountAsync(int customerId) => DbAsync(db => db.Invoices.CountAsync(i => i.CustomerId == customerId));

    [Fact]
    public async Task 検収前や出荷取消の伝票は請求書に載らない()
    {
        var client = await ClientAsync();
        var customer = await CustomerAsync(new Customer
        {
            Code = "T-ACPT", Name = "検収の確認", RevenueRecognitionBasis = RevenueRecognitionBasis.Acceptance, ClosingDayValues = [20],
        });
        var slipId = await ShipAsync(client, customer, "2027-01-05", billingDate: "2027-01-06");

        // 検収前は、請求日があっても締めの対象にならない。
        await CloseAsync(client, "2027-01-20", customer.Id);
        Assert.Equal(0, await InvoiceCountAsync(customer.Id));

        // 出荷を取り消しても、同じ。
        var (html, token) = await client.GetFormAsync($"/SalesSlips/Details/{slipId}");
        await client.PostFormAsync($"/SalesSlips/CancelShipment/{slipId}", token, new Dictionary<string, string> { ["rowVersion"] = ValueOf(html, "rowVersion") });
        await CloseAsync(client, "2027-01-20", customer.Id);
        Assert.Equal(0, await InvoiceCountAsync(customer.Id));
        Assert.Null((await DbAsync(db => db.SalesSlips.AsNoTracking().SingleAsync(s => s.Id == slipId))).InvoiceId);
    }

    [Fact]
    public async Task 赤伝で取り消した伝票と赤伝の請求日は変えられない()
    {
        var client = await ClientAsync();
        var customer = await CustomerAsync(new Customer { Code = "T-RED", Name = "赤伝の請求日", ClosingDayValues = [20] });
        var slipId = await ShipAsync(client, customer, "2027-01-10");
        var (html, token) = await client.GetFormAsync($"/SalesSlips/Details/{slipId}");
        await client.PostFormAsync($"/SalesSlips/Reverse/{slipId}", token, new Dictionary<string, string>
        {
            ["date"] = "2027-01-11", ["rowVersion"] = ValueOf(html, "rowVersion"),
        });

        var slips = await DbAsync(db => db.SalesSlips.AsNoTracking().Where(s => s.CustomerId == customer.Id).ToListAsync());
        Assert.Equal(2, slips.Count);
        var before = slips.ToDictionary(s => s.Id, s => s.BillingDate);

        foreach (var slip in slips)
        {
            var (detail, changeToken) = await client.GetFormAsync($"/SalesSlips/Details/{slip.Id}");
            Assert.DoesNotContain("請求日の変更", detail, StringComparison.Ordinal);
            await client.PostFormAsync($"/SalesSlips/BillingDate/{slip.Id}", changeToken, new Dictionary<string, string>
            {
                ["date"] = "2027-02-20", ["rowVersion"] = ValueOf(detail, "rowVersion").Length > 0 ? ValueOf(detail, "rowVersion") : Convert.ToBase64String(slip.RowVersion),
            });
        }

        var after = await DbAsync(db => db.SalesSlips.AsNoTracking().Where(s => s.CustomerId == customer.Id).ToListAsync());
        Assert.All(after, s => Assert.Equal(before[s.Id], s.BillingDate));
    }

    [Fact]
    public async Task 後から請求先を付けた得意先の未請求の売上も締められる()
    {
        var client = await ClientAsync();
        var customer = await CustomerAsync(new Customer { Code = "T-MOVE", Name = "付け替え前", ClosingDayValues = [20] });
        var billing = await CustomerAsync(new Customer { Code = "T-MOVEB", Name = "新しい請求先", ClosingDayValues = [20] });
        await ShipAsync(client, customer, "2027-01-10");

        await DbAsync(async db =>
        {
            (await db.Customers.SingleAsync(c => c.Id == customer.Id)).BillingCustomerId = billing.Id;
            return await db.SaveChangesAsync();
        });

        var preview = await client.GetStringAsync("/Invoices/Closing?closingDate=2027-01-20&customerCodeFrom=T-MOVE&customerCodeTo=T-MOVE");
        Assert.Contains("T-MOVE", preview, StringComparison.Ordinal);
        await CloseAsync(client, "2027-01-20", customer.Id);
        Assert.Equal(115m, (await DbAsync(db => db.Invoices.AsNoTracking().SingleAsync(i => i.CustomerId == customer.Id))).BilledAmount);
    }

    [Fact]
    public async Task 都度締めは動きがなければ繰越だけの請求書を作らない()
    {
        var client = await ClientAsync();
        var customer = await CustomerAsync(new Customer { Code = "T-EACH3", Name = "都度の繰り返し", ClosingType = ClosingType.PerTransaction, ClosingDayValues = [] });
        await ShipAsync(client, customer, "2027-03-02");

        await CloseAsync(client, "2027-03-10", customer.Id);
        var invoice = await DbAsync(db => db.Invoices.AsNoTracking().SingleAsync(i => i.CustomerId == customer.Id));
        Assert.Equal(new DateOnly(2027, 3, 2), invoice.PeriodFrom);

        await CloseAsync(client, "2027-03-11", customer.Id);
        Assert.Equal(1, await InvoiceCountAsync(customer.Id));
    }

    [Fact]
    public async Task 存在しない請求先を締めても500にならない()
    {
        var client = await ClientAsync();

        var response = await CloseAsync(client, "2027-03-10", 999_999);

        Assert.NotEqual(HttpStatusCode.InternalServerError, response.StatusCode);
    }

    [Fact]
    public async Task 出荷取消の伝票だけが残る付け替えた得意先は請求先として残らない()
    {
        var client = await ClientAsync();
        var customer = await CustomerAsync(new Customer
        {
            Code = "T-CXL2", Name = "取消後に付け替え", RevenueRecognitionBasis = RevenueRecognitionBasis.Acceptance, ClosingDayValues = [20],
        });
        var billing = await CustomerAsync(new Customer { Code = "T-CXL2B", Name = "新しい請求先", ClosingDayValues = [20] });
        var slipId = await ShipAsync(client, customer, "2027-01-05", billingDate: "2027-01-06");
        var (html, token) = await client.GetFormAsync($"/SalesSlips/Details/{slipId}");
        await client.PostFormAsync($"/SalesSlips/CancelShipment/{slipId}", token, new Dictionary<string, string> { ["rowVersion"] = ValueOf(html, "rowVersion") });
        await DbAsync(async db =>
        {
            (await db.Customers.SingleAsync(c => c.Id == customer.Id)).BillingCustomerId = billing.Id;
            return await db.SaveChangesAsync();
        });

        var cash = await DbAsync(db => db.LineCategories.Where(c => c.SlipKind == SlipKind.Receipt && c.Code == "11").Select(c => c.Id).SingleAsync());
        var (_, receiptToken) = await client.GetFormAsync("/Receipts/Create");
        await client.PostFormAsync("/Receipts/Create", receiptToken, new Dictionary<string, string>
        {
            ["CustomerId"] = $"{customer.Id}", ["ReceiptDate"] = "2027-01-15",
            ["Lines[0].LineCategoryId"] = $"{cash}", ["Lines[0].Amount"] = "1000",
        });

        // 請求先を付けた得意先には入金できない（取消した伝票だけが残っていても、請求先として扱わない）。
        Assert.Equal(0, await DbAsync(db => db.Receipts.CountAsync(r => r.CustomerId == customer.Id)));
    }

    [Fact]
    public async Task 付け替え前に請求した伝票の金額調整は得意先自身の請求先に入る()
    {
        var client = await ClientAsync();
        var customer = await CustomerAsync(new Customer { Code = "T-ADJ", Name = "付け替え前に請求", ClosingDayValues = [20] });
        var billing = await CustomerAsync(new Customer { Code = "T-ADJB", Name = "新しい請求先", ClosingDayValues = [20] });
        var slipId = await ShipAsync(client, customer, "2027-01-10");
        await CloseAsync(client, "2027-01-20", customer.Id);
        var slipNumber = (await DbAsync(db => db.SalesSlips.AsNoTracking().SingleAsync(s => s.Id == slipId))).SlipNumber;
        await DbAsync(async db =>
        {
            (await db.Customers.SingleAsync(c => c.Id == customer.Id)).BillingCustomerId = billing.Id;
            return await db.SaveChangesAsync();
        });
        var category = await DbAsync(db => db.LineCategories.Where(c => c.SlipKind == SlipKind.Sales && c.Code == "08").Select(c => c.Id).SingleAsync());

        var (_, token) = await client.GetFormAsync("/SalesSlips/Direct");
        var response = await client.PostFormAsync("/SalesSlips/Direct", token, new Dictionary<string, string>
        {
            ["CustomerId"] = $"{customer.Id}", ["SalesDate"] = "2027-02-05",
            ["Lines[0].LineCategoryId"] = $"{category}", ["Lines[0].ProductName"] = "金額調整", ["Lines[0].Unit"] = "",
            ["Lines[0].TaxCategory"] = "Standard", ["Lines[0].Quantity"] = "1", ["Lines[0].UnitPrice"] = "0",
            ["Lines[0].Amount"] = "-100", ["Lines[0].RelatedSlipNumber"] = slipNumber,
        });

        var adjustment = await DbAsync(db => db.SalesSlips.AsNoTracking().SingleAsync(s => s.Id == IdFrom(response)));
        Assert.Equal(customer.Id, adjustment.BillingCustomerId);
    }

    /// <summary>得意先の締め方を、後から変更する。</summary>
    private Task<int> ChangeScheduleAsync(int customerId, ClosingType type, params int[] days)
        => DbAsync(async db =>
        {
            var customer = await db.Customers.SingleAsync(c => c.Id == customerId);
            customer.ClosingType = type;
            customer.ClosingDayValues = [.. days];
            return await db.SaveChangesAsync();
        });

    private Task<List<Invoice>> InvoicesAsync(int customerId)
        => DbAsync(db => db.Invoices.AsNoTracking().Where(i => i.CustomerId == customerId).OrderBy(i => i.InvoiceNumber).ToListAsync());

    private Task<decimal> ReceivableAsync(int customerId)
        => DbAsync(db => (
            from j in db.JournalEntries
            from l in j.Lines
            join a in db.Accounts on l.AccountId equals a.Id
            where a.Code == SystemAccountCodes.AccountsReceivable && l.CustomerId == customerId
            select l.Debit - l.Credit).SumAsync());

    [Fact]
    public async Task 締めた後に締日を変えても残高と過去の請求書は変わらず次の締めに未請求が全部入る()
    {
        var client = await ClientAsync();
        var customer = await CustomerAsync(new Customer { Code = "T-CHG1", Name = "締日の変更", ClosingDayValues = [20] });
        await ShipAsync(client, customer, "2027-01-10");
        await CloseAsync(client, "2027-01-20", customer.Id);
        await ShipAsync(client, customer, "2027-01-25");
        var before = Assert.Single(await InvoicesAsync(customer.Id));
        var receivable = await ReceivableAsync(customer.Id);

        await ChangeScheduleAsync(customer.Id, ClosingType.Monthly, ClosingDay.EndOfMonthValue);

        Assert.Equal(receivable, await ReceivableAsync(customer.Id));
        var unchanged = Assert.Single(await InvoicesAsync(customer.Id));
        Assert.Equal((before.ClosingDate, before.DueDate, before.BilledAmount), (unchanged.ClosingDate, unchanged.DueDate, unchanged.BilledAmount));

        await CloseAsync(client, "2027-01-31", customer.Id);
        var next = (await InvoicesAsync(customer.Id))[1];
        Assert.Equal(new DateOnly(2027, 1, 21), next.PeriodFrom);
        Assert.Equal((115m, 105m, 230m), (next.PreviousAmount, next.SalesAmount, next.BilledAmount));
        Assert.Equal(receivable, next.BilledAmount);

        // 締日を早い日に戻しても、前回の締日以前では締められない。
        await ChangeScheduleAsync(customer.Id, ClosingType.Monthly, 20);
        await CloseAsync(client, "2027-01-20", customer.Id);
        Assert.Equal(2, await InvoiceCountAsync(customer.Id));
        await CloseAsync(client, "2027-02-20", customer.Id);
        var third = (await InvoicesAsync(customer.Id))[2];
        Assert.Equal((new DateOnly(2027, 2, 1), 230m, 230m), (third.PeriodFrom!.Value, third.PreviousAmount, third.BilledAmount));
    }

    [Fact]
    public async Task 締日を変えた後に締めを取り消すと新しい締日で締め直せる()
    {
        var client = await ClientAsync();
        var customer = await CustomerAsync(new Customer { Code = "T-CHG2", Name = "変更後の取消", ClosingDayValues = [20] });
        await ShipAsync(client, customer, "2027-01-10");
        await CloseAsync(client, "2027-01-20", customer.Id);
        await ShipAsync(client, customer, "2027-01-25");
        await ChangeScheduleAsync(customer.Id, ClosingType.Monthly, ClosingDay.EndOfMonthValue);

        var first = Assert.Single(await InvoicesAsync(customer.Id));
        var (html, token) = await client.GetFormAsync($"/Invoices/Details/{first.Id}");
        await client.PostFormAsync($"/Invoices/Cancel/{first.Id}", token, new Dictionary<string, string> { ["rowVersion"] = ValueOf(html, "rowVersion") });
        await CloseAsync(client, "2027-01-31", customer.Id);

        var again = (await InvoicesAsync(customer.Id))[1];
        Assert.Null(again.PeriodFrom);
        Assert.Equal((0m, 210m, 231m), (again.PreviousAmount, again.SalesAmount, again.BilledAmount));
    }

    [Fact]
    public async Task 日付締めから都度締めに変えると次の伝票の請求書に繰越が入る()
    {
        var client = await ClientAsync();
        var customer = await CustomerAsync(new Customer { Code = "T-CHG3", Name = "都度への変更", ClosingDayValues = [20] });
        await ShipAsync(client, customer, "2027-01-10");
        await CloseAsync(client, "2027-01-20", customer.Id);
        await ChangeScheduleAsync(customer.Id, ClosingType.PerTransaction);

        // 新しい売上も入金もない間は、繰越だけの請求書を作らない。
        await CloseAsync(client, "2027-01-22", customer.Id);
        Assert.Equal(1, await InvoiceCountAsync(customer.Id));

        await ShipAsync(client, customer, "2027-01-25");
        await CloseAsync(client, "2027-01-25", customer.Id);
        var next = (await InvoicesAsync(customer.Id))[1];
        Assert.Equal((115m, 105m, 230m), (next.PreviousAmount, next.SalesAmount, next.BilledAmount));
        Assert.True(next.IsPerTransaction);
    }

    [Fact]
    public async Task 締日の変更で区切りが変わると端数は請求書ごとに処理し残高は請求額と一致する()
    {
        var client = await ClientAsync();

        // 105円（10%）は消費税10.5円。伝票は1枚ずつ切り捨てて10円、請求書はまとめて1回だけ切り捨てる。
        async Task<Customer> ChangedAsync(string code)
        {
            var customer = await CustomerAsync(new Customer { Code = code, Name = "端数の確認", ClosingDayValues = [20] });
            await ShipAsync(client, customer, "2027-01-10");
            await ShipAsync(client, customer, "2027-01-15");
            await CloseAsync(client, "2027-01-20", customer.Id);
            await ShipAsync(client, customer, "2027-01-25");
            await ShipAsync(client, customer, "2027-02-05");
            await ChangeScheduleAsync(customer.Id, ClosingType.Monthly, ClosingDay.EndOfMonthValue);
            return customer;
        }

        // 1回目の請求書は 21円（伝票の合計20円との差の1円を調整）。
        var split = await ChangedAsync("T-FRC1");
        var merged = await ChangedAsync("T-FRC2");
        var first = Assert.Single(await InvoicesAsync(split.Id));
        Assert.Equal((21m, 1m, 231m), (first.TaxAmount, first.TaxAdjustment, first.BilledAmount));

        // 1月と2月を別々に締めると、端数は請求書ごとに切り捨てて、調整はない。
        await CloseAsync(client, "2027-01-31", split.Id);
        await CloseAsync(client, "2027-02-28", split.Id);
        var splitLast = (await InvoicesAsync(split.Id))[^1];
        Assert.Equal((10m, 0m, 461m), (splitLast.TaxAmount, splitLast.TaxAdjustment, splitLast.BilledAmount));
        Assert.Equal(splitLast.BilledAmount, await ReceivableAsync(split.Id));

        // まとめて締めると、21円になって1円を調整する。
        await CloseAsync(client, "2027-02-28", merged.Id);
        var mergedLast = (await InvoicesAsync(merged.Id))[^1];
        Assert.Equal((21m, 1m, 462m), (mergedLast.TaxAmount, mergedLast.TaxAdjustment, mergedLast.BilledAmount));
        Assert.Equal(mergedLast.BilledAmount, await ReceivableAsync(merged.Id));
    }

    [Fact]
    public async Task 端数の調整がある締めを締日の変更後に取り消すと調整も戻る()
    {
        var client = await ClientAsync();
        var customer = await CustomerAsync(new Customer { Code = "T-FRC3", Name = "調整の取消", ClosingDayValues = [20] });
        await ShipAsync(client, customer, "2027-01-10");
        await ShipAsync(client, customer, "2027-01-15");
        await CloseAsync(client, "2027-01-20", customer.Id);
        Assert.Equal(231m, await ReceivableAsync(customer.Id));
        await ShipAsync(client, customer, "2027-01-25");
        await ChangeScheduleAsync(customer.Id, ClosingType.Monthly, ClosingDay.EndOfMonthValue);

        var first = Assert.Single(await InvoicesAsync(customer.Id));
        var (html, token) = await client.GetFormAsync($"/Invoices/Details/{first.Id}");
        await client.PostFormAsync($"/Invoices/Cancel/{first.Id}", token, new Dictionary<string, string> { ["rowVersion"] = ValueOf(html, "rowVersion") });

        // 調整の1円が消えて、伝票の合計（115円×3枚）に戻る。
        Assert.Equal(345m, await ReceivableAsync(customer.Id));

        await CloseAsync(client, "2027-01-31", customer.Id);
        var again = (await InvoicesAsync(customer.Id))[1];
        Assert.Equal((31m, 1m, 346m), (again.TaxAmount, again.TaxAdjustment, again.BilledAmount));
        Assert.Equal(again.BilledAmount, await ReceivableAsync(customer.Id));
    }

    /// <summary>得意先の端数処理（消費税と金額）を、後から切り上げに変える。</summary>
    private Task<int> ChangeRoundingToCeilingAsync(int customerId)
        => DbAsync(async db =>
        {
            var customer = await db.Customers.SingleAsync(c => c.Id == customerId);
            customer.TaxRounding = RoundingMode.Ceiling;
            customer.AmountRounding = RoundingMode.Ceiling;
            return await db.SaveChangesAsync();
        });

    /// <summary>105円を3回出荷して締める（切り捨て：315円、消費税31円、請求額346円）。</summary>
    private async Task<Customer> ClosedWithThreeSlipsAsync(HttpClient client, string code)
    {
        var customer = await CustomerAsync(new Customer { Code = code, Name = "端数処理の変更", ClosingDayValues = [20] });
        await ShipAsync(client, customer, "2027-01-10");
        await ShipAsync(client, customer, "2027-01-12");
        await ShipAsync(client, customer, "2027-01-15");
        await CloseAsync(client, "2027-01-20", customer.Id);
        return customer;
    }

    [Fact]
    public async Task 締めた後に端数処理を変えても締めた請求書と伝票と残高は変わらない()
    {
        var client = await ClientAsync();
        var customer = await ClosedWithThreeSlipsAsync(client, "T-RND1");

        await ChangeRoundingToCeilingAsync(customer.Id);

        var invoice = Assert.Single(await InvoicesAsync(customer.Id));
        Assert.Equal((315m, 31m, 346m), (invoice.SalesAmount, invoice.TaxAmount, invoice.BilledAmount));
        Assert.Equal(346m, await ReceivableAsync(customer.Id));

        // 再発行する請求書も、締めたときの金額のまま。
        await using var scope = factory.Services.CreateAsyncScope();
        var model = await scope.ServiceProvider.GetRequiredService<InvoiceService>().BuildAsync(invoice.Id);
        Assert.Equal((31m, 346m), (model.TaxAmount, model.BilledAmount));

        var slips = await DbAsync(db => db.SalesSlips.AsNoTracking().Where(s => s.CustomerId == customer.Id).ToListAsync());
        Assert.All(slips, s => Assert.Equal((RoundingMode.Floor, 10m), (s.TaxRounding, s.TaxAmount)));
    }

    [Fact]
    public async Task 未請求の伝票は端数処理を変えると次の締めで新しい設定になる()
    {
        var client = await ClientAsync();
        var customer = await CustomerAsync(new Customer { Code = "T-RND2", Name = "未請求の端数", ClosingDayValues = [20] });
        await ShipAsync(client, customer, "2027-01-10");
        await ShipAsync(client, customer, "2027-01-12");
        await ShipAsync(client, customer, "2027-01-15");

        await ChangeRoundingToCeilingAsync(customer.Id);
        await CloseAsync(client, "2027-01-20", customer.Id);

        // 伝票は作ったときの切り捨て（10円×3）のまま。請求書は締める時点の切り上げ（31.5→32円）で、差の2円を調整する。
        var invoice = Assert.Single(await InvoicesAsync(customer.Id));
        Assert.Equal((32m, 2m, 347m), (invoice.TaxAmount, invoice.TaxAdjustment, invoice.BilledAmount));
        Assert.Equal(347m, await ReceivableAsync(customer.Id));
    }

    [Fact]
    public async Task 端数処理を変えた後に取り消して締め直すと新しい設定の金額になる()
    {
        var client = await ClientAsync();
        var customer = await ClosedWithThreeSlipsAsync(client, "T-RND3");
        await ChangeRoundingToCeilingAsync(customer.Id);

        var first = Assert.Single(await InvoicesAsync(customer.Id));
        var (html, token) = await client.GetFormAsync($"/Invoices/Details/{first.Id}");
        await client.PostFormAsync($"/Invoices/Cancel/{first.Id}", token, new Dictionary<string, string> { ["rowVersion"] = ValueOf(html, "rowVersion") });
        await CloseAsync(client, "2027-01-20", customer.Id);

        var again = (await InvoicesAsync(customer.Id))[1];
        Assert.Equal((32m, 347m), (again.TaxAmount, again.BilledAmount));
        Assert.Equal(347m, await ReceivableAsync(customer.Id));
    }

    private Task<int> ChangeBillingCustomerAsync(int customerId, int? billingCustomerId)
        => DbAsync(async db =>
        {
            (await db.Customers.SingleAsync(c => c.Id == customerId)).BillingCustomerId = billingCustomerId;
            return await db.SaveChangesAsync();
        });

    [Fact]
    public async Task 締めた後に請求先を付けると締めた残高は元の得意先に残り新しい売上は請求先に入る()
    {
        var client = await ClientAsync();
        var customer = await CustomerAsync(new Customer { Code = "T-BIL1", Name = "後から本社払い", ClosingDayValues = [20] });
        var billing = await CustomerAsync(new Customer { Code = "T-BIL1H", Name = "本社", ClosingDayValues = [20] });
        await ShipAsync(client, customer, "2027-01-10");
        await CloseAsync(client, "2027-01-20", customer.Id);

        await ChangeBillingCustomerAsync(customer.Id, billing.Id);
        await ShipAsync(client, customer, "2027-02-10");

        // 締めた請求書と残高は元の得意先のまま。新しい売上は請求先の残高になる。
        Assert.Equal(115m, Assert.Single(await InvoicesAsync(customer.Id)).BilledAmount);
        Assert.Equal((115m, 115m), (await ReceivableAsync(customer.Id), await ReceivableAsync(billing.Id)));

        // 次の締め。元の得意先は繰越だけ、請求先は新しい売上だけ。
        await CloseAsync(client, "2027-02-20", customer.Id, billing.Id);
        var old = (await InvoicesAsync(customer.Id))[1];
        Assert.Equal((115m, 0m, 115m), (old.PreviousAmount, old.SalesAmount, old.BilledAmount));
        var head = Assert.Single(await InvoicesAsync(billing.Id));
        Assert.Equal((0m, 105m, 115m), (head.PreviousAmount, head.SalesAmount, head.BilledAmount));
    }

    [Fact]
    public async Task 請求先を別の会社に変えると変更前の伝票は前の請求先に請求する()
    {
        var client = await ClientAsync();
        var first = await CustomerAsync(new Customer { Code = "T-BIL2A", Name = "前の請求先", ClosingDayValues = [20] });
        var second = await CustomerAsync(new Customer { Code = "T-BIL2B", Name = "後の請求先", ClosingDayValues = [20] });
        var customer = await CustomerAsync(new Customer { Code = "T-BIL2", Name = "支店", BillingCustomerId = first.Id });
        await ShipAsync(client, customer, "2027-01-10");

        await ChangeBillingCustomerAsync(customer.Id, second.Id);
        await ShipAsync(client, customer, "2027-01-15");
        await CloseAsync(client, "2027-01-20", first.Id, second.Id);

        Assert.Equal(115m, Assert.Single(await InvoicesAsync(first.Id)).BilledAmount);
        Assert.Equal(115m, Assert.Single(await InvoicesAsync(second.Id)).BilledAmount);
        Assert.Equal(0, await InvoiceCountAsync(customer.Id));
    }
}
