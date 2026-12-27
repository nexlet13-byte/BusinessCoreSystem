using System.Net;
using System.Text.RegularExpressions;
using BusinessCore.Application.Billing;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

public class BillingTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private async Task<HttpClient> ClientAsync(string userName = "admin@demo.local")
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync(userName);
        return client;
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

    /// <summary>105円（10%）を1個受注して出荷する（出荷基準なので出荷日に計上）。</summary>
    private async Task ShipAsync(HttpClient client, Customer customer, string date)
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
        IdFrom(await client.PostFormAsync("/SalesSlips/Create", shipToken, new Dictionary<string, string>
        {
            ["OrderId"] = $"{orderId}",
            ["ShipmentDate"] = date,
            ["OrderRowVersion"] = ValueOf(html, "OrderRowVersion"),
            ["Lines[0].OrderLineNo"] = "1",
            ["Lines[0].Quantity"] = "1",
        }));
    }

    private static async Task<HttpResponseMessage> CloseAsync(HttpClient client, string date, params int[] customerIds)
    {
        var (_, token) = await client.GetFormAsync("/Receipts/Create");
        var fields = new List<KeyValuePair<string, string>>
        {
            new("__RequestVerificationToken", token),
            new("closingDate", date),
        };
        fields.AddRange(customerIds.Select(id => new KeyValuePair<string, string>("customerIds", $"{id}")));
        return await client.PostAsync(new Uri("/Invoices/Close", UriKind.Relative), new FormUrlEncodedContent(fields));
    }

    private Task<List<Invoice>> InvoicesAsync(int customerId)
        => DbAsync(db => db.Invoices.AsNoTracking().Where(i => i.CustomerId == customerId).OrderBy(i => i.InvoiceNumber).ToListAsync());

    /// <summary>仕訳から求めた、その請求先の売掛金の残高。</summary>
    private Task<decimal> ReceivableAsync(int customerId)
        => DbAsync(db => (
            from j in db.JournalEntries
            from l in j.Lines
            join a in db.Accounts on l.AccountId equals a.Id
            where a.Code == SystemAccountCodes.AccountsReceivable && l.CustomerId == customerId
            select l.Debit - l.Credit).SumAsync());

    [Fact]
    public async Task 得意先コードの範囲で締めの対象を出し臨時締めは初めはチェックしない()
    {
        var client = await ClientAsync();
        var onDay = await CustomerAsync(new Customer { Code = "T-RNG1", Name = "締日の会社", ClosingDayValues = [20] });
        var offDay = await CustomerAsync(new Customer { Code = "T-RNG2", Name = "臨時の会社", ClosingDayValues = [25] });
        var outside = await CustomerAsync(new Customer { Code = "T-RNG3", Name = "範囲外の会社", ClosingDayValues = [20] });
        foreach (var customer in new[] { onDay, offDay, outside })
        {
            await ShipAsync(client, customer, "2027-01-10");
        }

        static string CheckBoxOf(string html, Customer customer)
            => Regex.Match(html, $"<input[^>]*name=\"customerIds\" value=\"{customer.Id}\"[^>]*>").Value;

        var ranged = await client.GetStringAsync("/Invoices/Closing?closingDate=2027-01-20&customerCodeFrom=t-rng1&customerCodeTo=T-RNG2");
        Assert.Contains("checked=", CheckBoxOf(ranged, onDay), StringComparison.Ordinal);
        Assert.NotEmpty(CheckBoxOf(ranged, offDay));
        Assert.DoesNotContain("checked=", CheckBoxOf(ranged, offDay), StringComparison.Ordinal);
        Assert.Empty(CheckBoxOf(ranged, outside));

        // 範囲を指定しなければ、締日が合う請求先だけが出る。
        var all = await client.GetStringAsync("/Invoices/Closing?closingDate=2027-01-20");
        Assert.NotEmpty(CheckBoxOf(all, onDay));
        Assert.NotEmpty(CheckBoxOf(all, outside));
        Assert.Empty(CheckBoxOf(all, offDay));

        var reversed = WebUtility.HtmlDecode(
            await client.GetStringAsync("/Invoices/Closing?closingDate=2027-01-20&customerCodeFrom=T-RNG2&customerCodeTo=T-RNG1"));
        Assert.Contains("開始が終了より後", reversed, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ハイフンを含むコードの範囲は一覧の並びの順で指定できる()
    {
        var client = await ClientAsync();
        var first = await CustomerAsync(new Customer { Code = "T-HY1", Name = "ハイフンなし", ClosingDayValues = [20] });
        var second = await CustomerAsync(new Customer { Code = "T-HY-2", Name = "ハイフンあり", ClosingDayValues = [20] });
        foreach (var customer in new[] { first, second })
        {
            await ShipAsync(client, customer, "2027-01-10");
        }

        // データベースの並びは T-HY1、T-HY-2（文字コード順とは逆）。
        var html = WebUtility.HtmlDecode(
            await client.GetStringAsync("/Invoices/Closing?closingDate=2027-01-20&customerCodeFrom=T-HY1&customerCodeTo=T-HY-2"));

        Assert.DoesNotContain("開始が終了より後", html, StringComparison.Ordinal);
        Assert.Contains($"value=\"{first.Id}\"", html, StringComparison.Ordinal);
        Assert.Contains($"value=\"{second.Id}\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 締めて入金し次の締めで繰り越し取り消してやり直せる()
    {
        var client = await ClientAsync();
        var customer = await CustomerAsync(new Customer { Code = "T-BILL", Name = "請求の確認", ClosingDayValues = [20] });
        await ShipAsync(client, customer, "2027-01-05");
        await ShipAsync(client, customer, "2027-01-10");
        await ShipAsync(client, customer, "2027-01-20");
        await ShipAsync(client, customer, "2027-01-21"); // 次の締め

        var preview = await client.GetStringAsync("/Invoices/Closing?closingDate=2027-01-20&customerCodeFrom=T-BILL&customerCodeTo=T-BILL");
        Assert.Contains("data-billed=\"T-BILL\">346<", preview, StringComparison.Ordinal);

        var closed = await CloseAsync(client, "2027-01-20", customer.Id);
        Assert.Equal(HttpStatusCode.Redirect, closed.StatusCode);
        var first = Assert.Single(await InvoicesAsync(customer.Id));

        // 締めた直後は、作った請求書の一覧と PDF を出す結果画面に移る。
        var location = closed.Headers.Location!.ToString();
        Assert.StartsWith("/Invoices/Closed", location, StringComparison.Ordinal);
        var result = await client.GetStringAsync(location);
        Assert.Contains(first.InvoiceNumber, result, StringComparison.Ordinal);
        Assert.Contains($"/Invoices/BatchPdf?ids={first.Id}", result, StringComparison.Ordinal);
        // 315円×10% = 31円（伝票の合計は30円なので1円を調整）。支払は翌月末で、2/28 が日曜なので翌営業日の 3/1。
        Assert.Equal((315m, 31m, 1m, 346m), (first.SalesAmount, first.TaxAmount, first.TaxAdjustment, first.BilledAmount));
        Assert.Equal(new DateOnly(2027, 3, 1), first.DueDate);

        // 入力画面の取引状況：売掛残高、直近の請求。支払期限の前なので未回収は請求額の全部。
        var status = WebUtility.HtmlDecode(await client.GetStringAsync($"/Lookup/Balance?customerId={customer.Id}"));
        Assert.Contains("data-balance=\"receivable\">461<", status, StringComparison.Ordinal);
        Assert.Contains("data-balance=\"unpaid\">346<", status, StringComparison.Ordinal);
        Assert.Contains("2027/01/20", status, StringComparison.Ordinal);
        Assert.DoesNotContain("data-balance=\"breakdown\"", status, StringComparison.Ordinal); // 内訳は入金の画面（detail）だけ

        // 入金の画面では、請求書の内訳（前回請求額 − 入金額 ＝ 繰越額、売上、消費税、請求額）と、次の入金予定日の見込みも出る。
        var detail = WebUtility.HtmlDecode(await client.GetStringAsync($"/Lookup/Balance?customerId={customer.Id}&detail=true"));
        Assert.Contains("data-balance=\"breakdown\"", detail, StringComparison.Ordinal);
        Assert.Contains(first.InvoiceNumber, detail, StringComparison.Ordinal);
        Assert.Contains("<td>315</td>", detail, StringComparison.Ordinal);
        Assert.Contains("<td>31</td>", detail, StringComparison.Ordinal);
        Assert.Contains("<td class=\"fw-bold\">346</td>", detail, StringComparison.Ordinal);
        Assert.Contains("<td>2027/03/01</td>", detail, StringComparison.Ordinal);
        Assert.Contains("の入金予定日は", detail, StringComparison.Ordinal);

        // 入金予定日の前なら印は出ない（実際の今日に左右されないよう、入金予定日を遠い先に固定して確かめる）。
        await DbAsync(db => db.Database.ExecuteSqlRawAsync("UPDATE [Invoices] SET [DueDate] = '2099-12-31' WHERE [Id] = {0}", first.Id));
        var notYet = await client.GetStringAsync($"/Lookup/Balance?customerId={customer.Id}&detail=true");
        Assert.DoesNotContain("入金予定日を過ぎています", WebUtility.HtmlDecode(notYet), StringComparison.Ordinal);

        // 入金予定日を過ぎても未回収が残っていれば、印を出す。
        await DbAsync(db => db.Database.ExecuteSqlRawAsync("UPDATE [Invoices] SET [DueDate] = '2020-01-31' WHERE [Id] = {0}", first.Id));
        var overdue = await client.GetStringAsync($"/Lookup/Balance?customerId={customer.Id}&detail=true");
        Assert.Contains("入金予定日を過ぎています", WebUtility.HtmlDecode(overdue), StringComparison.Ordinal);
        await DbAsync(db => db.Database.ExecuteSqlRawAsync("UPDATE [Invoices] SET [DueDate] = '2027-03-01' WHERE [Id] = {0}", first.Id));

        // 請求書のない得意先は、内訳を出さない。
        var none = await CustomerAsync(new Customer { Code = "T-BILL0", Name = "請求書なし", ClosingDayValues = [20] });
        var empty = await client.GetStringAsync($"/Lookup/Balance?customerId={none.Id}&detail=true");
        Assert.DoesNotContain("data-balance=\"breakdown\"", empty, StringComparison.Ordinal);

        // 入金して次の締め。振込手数料も売掛金から消す。
        var transfer = await CategoryAsync("01");
        var bankFee = await CategoryAsync("07");
        var (_, receiptToken) = await client.GetFormAsync("/Receipts/Create");
        IdFrom(await client.PostFormAsync("/Receipts/Create", receiptToken, new Dictionary<string, string>
        {
            ["CustomerId"] = $"{customer.Id}",
            ["ReceiptDate"] = "2027-02-10",
            ["Lines[0].LineCategoryId"] = $"{transfer}",
            ["Lines[0].Amount"] = "300",
            ["Lines[0].BankAccountId"] = $"{await BankAccountIdAsync()}",
            ["Lines[1].LineCategoryId"] = $"{bankFee}",
            ["Lines[1].Amount"] = "40",
        }));
        await CloseAsync(client, "2027-02-20", customer.Id);
        var second = (await InvoicesAsync(customer.Id))[1];
        Assert.Equal((346m, 340m, 105m, 10m, 121m),
            (second.PreviousAmount, second.ReceiptAmount, second.SalesAmount, second.TaxAmount, second.BilledAmount));
        Assert.Equal(second.BilledAmount, await ReceivableAsync(customer.Id));

        // 古い請求書は先に取り消せない。
        var (html, token) = await client.GetFormAsync($"/Invoices/Details/{second.Id}");
        var blocked = await client.PostFormAsync($"/Invoices/Cancel/{first.Id}", token, new Dictionary<string, string> { ["rowVersion"] = string.Empty });
        Assert.Equal(HttpStatusCode.Redirect, blocked.StatusCode);
        Assert.Equal(InvoiceStatus.Issued, (await InvoicesAsync(customer.Id))[0].Status);

        // 新しい方を取り消すと、売上と入金が未請求に戻り、締め直せる。
        await client.PostFormAsync($"/Invoices/Cancel/{second.Id}", token, new Dictionary<string, string> { ["rowVersion"] = ValueOf(html, "rowVersion") });
        Assert.Equal(InvoiceStatus.Cancelled, (await InvoicesAsync(customer.Id))[1].Status);
        Assert.Equal(1, await DbAsync(db => db.Receipts.CountAsync(r => r.CustomerId == customer.Id && r.InvoiceId == null)));
        await CloseAsync(client, "2027-02-20", customer.Id);
        Assert.Equal(121m, (await InvoicesAsync(customer.Id))[2].BilledAmount);

        // 同じ締日では二重に締めない。
        await CloseAsync(client, "2027-02-20", customer.Id);
        Assert.Equal(3, (await InvoicesAsync(customer.Id)).Count);

        var pdf = await client.GetAsync(new Uri($"/Invoices/Pdf/{first.Id}", UriKind.Relative));
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType!.MediaType);
        Assert.Equal("%PDF"u8.ToArray(), (await pdf.Content.ReadAsByteArrayAsync())[..4]);

        // まとめた PDF。締めを取り消した請求書が混ざると発行しない。
        var issued = (await InvoicesAsync(customer.Id)).Where(i => i.Status == InvoiceStatus.Issued).ToList();
        var batch = await client.GetAsync(new Uri($"/Invoices/BatchPdf?ids={issued[0].Id}&ids={issued[1].Id}", UriKind.Relative));
        Assert.Equal("application/pdf", batch.Content.Headers.ContentType!.MediaType);
        Assert.Equal("%PDF"u8.ToArray(), (await batch.Content.ReadAsByteArrayAsync())[..4]);
        var rejected = await client.GetAsync(new Uri($"/Invoices/BatchPdf?ids={second.Id}", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Redirect, rejected.StatusCode);
    }

    private Task<int> CategoryAsync(string code)
        => DbAsync(db => db.LineCategories.Where(c => c.SlipKind == SlipKind.Receipt && c.Code == code).Select(c => c.Id).SingleAsync());

    [Fact]
    public async Task 相殺と値引きと入金差額を1枚の入金で仕訳にする()
    {
        var client = await ClientAsync();
        var customer = await CustomerAsync(new Customer { Code = "T-MIX", Name = "複数明細" });
        var offset = await CategoryAsync("06");
        var discount = await CategoryAsync("08");
        var difference = await CategoryAsync("10");
        var supplierId = await SupplierIdAsync();
        var (_, token) = await client.GetFormAsync("/Receipts/Create");

        var response = await client.PostFormAsync("/Receipts/Create", token, new Dictionary<string, string>
        {
            ["CustomerId"] = $"{customer.Id}",
            ["ReceiptDate"] = "2027-02-10",
            ["Lines[0].LineCategoryId"] = $"{offset}",
            ["Lines[0].Amount"] = "1000",
            ["Lines[0].SupplierId"] = $"{supplierId}",
            ["Lines[1].LineCategoryId"] = $"{discount}",
            ["Lines[1].Amount"] = "108",
            ["Lines[1].TaxCategory"] = "2",
            ["Lines[2].LineCategoryId"] = $"{difference}",
            ["Lines[2].Amount"] = "-3",
        });

        var id = IdFrom(response);
        var journal = await DbAsync(db => db.Receipts.Where(r => r.Id == id)
            .SelectMany(r => r.JournalEntry!.Lines)
            .Join(db.Accounts, l => l.AccountId, a => a.Id, (l, a) => new { a.Name, l.Debit, l.Credit, l.LineNo })
            .OrderBy(x => x.LineNo)
            .ToListAsync());
        Assert.Equal(
            ["買掛金 1000/0", "売上 100/0", "仮受消費税 8/0", "雑収入 0/3", "売掛金 0/1105"],
            journal.Select(x => $"{x.Name} {x.Debit:0}/{x.Credit:0}"));
    }

    [Fact]
    public async Task 請求日を後ろにした伝票は次の締めに回る()
    {
        var client = await ClientAsync();
        var customer = await CustomerAsync(new Customer { Code = "T-DATE", Name = "請求日", ClosingDayValues = [20] });
        await ShipAsync(client, customer, "2027-01-10");
        var slip = await DbAsync(db => db.SalesSlips.AsNoTracking().SingleAsync(s => s.CustomerId == customer.Id));
        Assert.Equal(new DateOnly(2027, 1, 10), slip.BillingDate);

        var (html, token) = await client.GetFormAsync($"/SalesSlips/Details/{slip.Id}");
        var changed = await client.PostFormAsync($"/SalesSlips/BillingDate/{slip.Id}", token, new Dictionary<string, string>
        {
            ["date"] = "2027-01-21",
            ["rowVersion"] = ValueOf(html, "rowVersion"),
        });
        Assert.Equal(HttpStatusCode.Redirect, changed.StatusCode);

        await CloseAsync(client, "2027-01-20", customer.Id);
        Assert.Empty(await InvoicesAsync(customer.Id)); // 締める対象がない
        await CloseAsync(client, "2027-02-20", customer.Id);
        Assert.Equal(115m, Assert.Single(await InvoicesAsync(customer.Id)).BilledAmount);
    }

    [Fact]
    public async Task 都度締めは伝票ごとに請求書を作り請求先の下の得意先もまとめる()
    {
        var client = await ClientAsync();
        var billing = await CustomerAsync(new Customer { Code = "T-EACH", Name = "都度の本社", ClosingType = ClosingType.PerTransaction, ClosingDayValues = [] });
        var branch = await CustomerAsync(new Customer { Code = "T-EACH2", Name = "都度の支店", BillingCustomerId = billing.Id });
        await ShipAsync(client, billing, "2027-03-02");
        await ShipAsync(client, branch, "2027-03-05");

        await CloseAsync(client, "2027-03-10", billing.Id);

        var invoices = await InvoicesAsync(billing.Id);
        Assert.Equal(2, invoices.Count);
        Assert.Equal((115m, 230m), (invoices[0].BilledAmount, invoices[1].BilledAmount));
        Assert.Equal(115m, invoices[1].PreviousAmount);
    }

    [Fact]
    public async Task 都度締めの入金は最初の請求書だけに載り締日は前回の請求書の締日より前に戻らない()
    {
        var client = await ClientAsync();
        var customer = await CustomerAsync(new Customer { Code = "T-EACH3", Name = "都度の入金の会社", ClosingType = ClosingType.PerTransaction, ClosingDayValues = [] });
        await ShipAsync(client, customer, "2027-03-02");
        await ShipAsync(client, customer, "2027-03-05");
        // 2枚目の伝票（3/5）より後の日付の入金。最初の請求書の締日は、入金の日付（3/8）になる。
        var transfer = await CategoryAsync("01");
        var (_, receiptToken) = await client.GetFormAsync("/Receipts/Create");
        IdFrom(await client.PostFormAsync("/Receipts/Create", receiptToken, new Dictionary<string, string>
        {
            ["CustomerId"] = $"{customer.Id}",
            ["ReceiptDate"] = "2027-03-08",
            ["Lines[0].LineCategoryId"] = $"{transfer}",
            ["Lines[0].Amount"] = "100",
            ["Lines[0].BankAccountId"] = $"{await BankAccountIdAsync()}",
        }));

        await CloseAsync(client, "2027-03-10", customer.Id);

        var invoices = await InvoicesAsync(customer.Id);
        Assert.Equal(2, invoices.Count);
        // 入金は最初の請求書だけに載り、2枚目の前回請求額は、最初の請求額（115 − 100）になる。
        Assert.Equal((100m, 0m), (invoices[0].ReceiptAmount, invoices[1].ReceiptAmount));
        Assert.Equal(15m, invoices[1].PreviousAmount);
        // 2枚目の伝票は3/5だが、締日は前回の請求書の締日（3/8）より前に戻さない。
        Assert.Equal([new DateOnly(2027, 3, 8), new DateOnly(2027, 3, 8)], invoices.Select(i => i.ClosingDate).ToArray());
    }

    [Fact]
    public async Task 日付締めは締め済みの日付以前では締められない()
    {
        var client = await ClientAsync();
        var customer = await CustomerAsync(new Customer { Code = "T-DONE", Name = "締め済みの会社", ClosingDayValues = [20] });
        await ShipAsync(client, customer, "2027-01-10");
        await CloseAsync(client, "2027-01-20", customer.Id);

        // 同じ日付でもう一度締めようとすると、締め済みとして断られ、請求書は増えない（画面の候補から外れていても、直接呼ばれた場合の備え）。
        var error = await Assert.ThrowsAsync<DomainException>(() => WithAsync(sp => sp.GetRequiredService<ClosingService>()
            .CloseAsync(new DateOnly(2027, 1, 20), [customer.Id])));
        Assert.Contains("締め済み", error.Message, StringComparison.Ordinal);
        Assert.Single(await InvoicesAsync(customer.Id));
    }

    [Fact]
    public async Task 営業は入金と締めができない()
    {
        var client = await ClientAsync("sales@demo.local");

        foreach (var url in new[] { "/Receipts/Create", "/Invoices/Closing" })
        {
            var response = await client.GetAsync(new Uri(url, UriKind.Relative));
            Assert.Contains("AccessDenied", response.Headers.Location!.ToString(), StringComparison.Ordinal);
        }
    }
}
