using System.Net;
using System.Text.RegularExpressions;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Infrastructure.Persistence;
using BusinessCore.Infrastructure.Persistence.Seed;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

public class SlipCorrectionTests(BusinessCoreWebFactory factory) : IClassFixture<BusinessCoreWebFactory>
{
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

    private Task<int> CategoryAsync(string code)
        => DbAsync(db => db.LineCategories.Where(c => c.SlipKind == SlipKind.Sales && c.Code == code).Select(c => c.Id).SingleAsync());

    private Task<SalesSlip> SlipAsync(int id)
        => DbAsync(db => db.SalesSlips.AsNoTracking().Include(s => s.Lines).SingleAsync(s => s.Id == id));

    [Fact]
    public async Task 請求前は訂正し請求後は調整の区分で次の請求に載せる()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("admin@demo.local");
        var customer = new Customer { Code = "T-FIX", Name = "訂正の確認" };
        await DbAsync(async db =>
        {
            db.Customers.Add(customer);
            return await db.SaveChangesAsync();
        });
        var productId = await DbAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());

        var (_, token) = await client.GetFormAsync("/SalesSlips/Direct");
        var originalId = IdFrom(await client.PostFormAsync("/SalesSlips/Direct", token, new Dictionary<string, string>
        {
            ["CustomerId"] = $"{customer.Id}",
            ["SalesDate"] = "2027-01-10",
            ["Lines[0].ProductId"] = $"{productId}",
            ["Lines[0].Quantity"] = "10",
            ["Lines[0].UnitPrice"] = "100",
        }));

        // 請求前：訂正の画面で数量を直すと、赤伝と訂正後の伝票ができる。
        var (html, correctToken) = await client.GetFormAsync($"/SalesSlips/Correct/{originalId}");
        var correctedId = IdFrom(await client.PostFormAsync($"/SalesSlips/Correct/{originalId}", correctToken, new Dictionary<string, string>
        {
            ["RowVersion"] = ValueOf(html, "RowVersion"),
            ["Lines[0].LineNo"] = "1",
            ["Lines[0].Quantity"] = "8",
            ["Lines[0].UnitPrice"] = "100",
            ["Lines[0].Amount"] = "",
        }));

        var original = await SlipAsync(originalId);
        var corrected = await SlipAsync(correctedId);
        Assert.Equal(SalesSlipStatus.Reversed, original.Status);
        Assert.Equal((originalId, 800m, 80m), (corrected.CorrectionOfId, corrected.AmountExcludingTax, corrected.TaxAmount));
        Assert.Equal(-1000m, await DbAsync(db => db.SalesSlips.Where(s => s.ReversalOfId == originalId).Select(s => s.AmountExcludingTax).SingleAsync()));
        var details = WebUtility.HtmlDecode(await client.GetStringAsync($"/SalesSlips/Details/{correctedId}"));
        Assert.Contains("を訂正した伝票です。", details, StringComparison.Ordinal);

        // 締めた後は訂正できない。
        var (_, closeToken) = await client.GetFormAsync("/Receipts/Create");
        await client.PostFormAsync("/Invoices/Close", closeToken, new Dictionary<string, string>
        {
            ["closingDate"] = "2027-01-31",
            ["customerIds"] = $"{customer.Id}",
        });
        Assert.NotNull((await SlipAsync(correctedId)).InvoiceId);
        var blocked = await client.GetAsync(new Uri($"/SalesSlips/Correct/{correctedId}", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Redirect, blocked.StatusCode);

        // 請求後は、直接売上の金額調整と消費税調整で直す。
        var amountCategory = await CategoryAsync("08");
        var taxCategory = await CategoryAsync("09");
        var (_, adjustToken) = await client.GetFormAsync("/SalesSlips/Direct");
        var fields = new Dictionary<string, string>
        {
            ["CustomerId"] = $"{customer.Id}",
            ["SalesDate"] = "2027-02-05",
            ["Lines[0].LineCategoryId"] = $"{amountCategory}",
            ["Lines[0].ProductName"] = "金額調整",
            ["Lines[0].Unit"] = "",
            ["Lines[0].TaxCategory"] = "Standard",
            ["Lines[0].Quantity"] = "1",
            ["Lines[0].UnitPrice"] = "0",
            ["Lines[0].Amount"] = "-100",
            ["Lines[0].RelatedSlipNumber"] = "SL999999",
            ["Lines[1].LineCategoryId"] = $"{taxCategory}",
            ["Lines[1].ProductName"] = "消費税調整",
            ["Lines[1].Unit"] = "",
            ["Lines[1].TaxCategory"] = "Standard",
            ["Lines[1].Quantity"] = "1",
            ["Lines[1].UnitPrice"] = "0",
            ["Lines[1].Amount"] = "-1",
            ["Lines[1].RelatedSlipNumber"] = corrected.SlipNumber,
        };

        var preview = WebUtility.HtmlDecode(await (await client.PostFormAsync("/SalesSlips/PreviewDirect", adjustToken, fields))
            .Content.ReadAsStringAsync());
        Assert.Contains("data-total=\"including\">-111 円", preview, StringComparison.Ordinal);

        var invalid = await client.PostFormAsync("/SalesSlips/Direct", adjustToken, fields);
        Assert.Contains("この請求先の伝票にありません。", WebUtility.HtmlDecode(await invalid.Content.ReadAsStringAsync()), StringComparison.Ordinal);

        fields["Lines[0].RelatedSlipNumber"] = corrected.SlipNumber;
        var adjustId = IdFrom(await client.PostFormAsync("/SalesSlips/Direct", adjustToken, fields));
        var adjustment = await SlipAsync(adjustId);
        Assert.Equal((-100m, -11m), (adjustment.AmountExcludingTax, adjustment.TaxAmount));
        Assert.Equal(corrected.SlipNumber, adjustment.Lines[0].RelatedSlipNumber);

        await client.PostFormAsync("/Invoices/Close", closeToken, new Dictionary<string, string>
        {
            ["closingDate"] = "2027-02-28",
            ["customerIds"] = $"{customer.Id}",
        });
        var invoice = await DbAsync(db => db.Invoices.AsNoTracking()
            .Where(i => i.CustomerId == customer.Id).OrderByDescending(i => i.InvoiceNumber).FirstAsync());
        // 前回の880円に、調整の -111円が加わる。
        Assert.Equal((-100m, -11m, 769m), (invoice.SalesAmount, invoice.TaxAmount, invoice.BilledAmount));
        var pdf = await client.GetAsync(new Uri($"/Invoices/Pdf/{invoice.Id}", UriKind.Relative));
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType!.MediaType);
    }

    [Fact]
    public async Task 区分を登録済みのデータベースにも調整の区分を追加する()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>();
        // 調整の区分がない、以前の状態にする。ほかのテストと同じ DB なので、確認したら元の状態になる。
        var seeder = scope.ServiceProvider.GetRequiredService<DataSeeder>();
        await db.LineCategories.Where(c => c.Behavior == LineBehavior.TaxAdjust).ExecuteDeleteAsync();

        await seeder.SeedAsync(includeSampleData: false);

        Assert.Equal(["08", "09"], await db.LineCategories
            .Where(c => c.Behavior == LineBehavior.AmountAdjust || c.Behavior == LineBehavior.TaxAdjust)
            .OrderBy(c => c.Code).Select(c => c.Code).ToListAsync());
    }

    [Fact]
    public async Task 金額調整ではない区分にマイナスの金額は入力できない()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("sales@demo.local");
        var customerId = await DbAsync(db => db.Customers.Select(c => c.Id).FirstOrDefaultAsync());
        if (customerId == 0)
        {
            customerId = await DbAsync(async db =>
            {
                var customer = new Customer { Code = "T-NEG", Name = "マイナス" };
                db.Customers.Add(customer);
                await db.SaveChangesAsync();
                return customer.Id;
            });
        }

        var productId = await DbAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());
        var (_, token) = await client.GetFormAsync("/SalesSlips/Direct");

        var response = await client.PostFormAsync("/SalesSlips/Direct", token, new Dictionary<string, string>
        {
            ["CustomerId"] = $"{customerId}",
            ["SalesDate"] = "2027-01-10",
            ["Lines[0].ProductId"] = $"{productId}",
            ["Lines[0].Quantity"] = "1",
            ["Lines[0].UnitPrice"] = "100",
            ["Lines[0].Amount"] = "-50",
        });

        Assert.Contains("金額は0以上で入力してください。", WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()), StringComparison.Ordinal);
    }
}
