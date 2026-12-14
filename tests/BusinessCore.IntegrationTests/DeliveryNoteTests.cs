using System.Net;
using BusinessCore.Application.Billing;
using BusinessCore.Application.Reports;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Tax;
using BusinessCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

public class DeliveryNoteTests(BusinessCoreWebFactory factory) : IClassFixture<BusinessCoreWebFactory>
{
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8DwHwAFBQIAX8jx0gAAAABJRU5ErkJggg==");

    private async Task<T> QueryAsync<T>(Func<IServiceProvider, Task<T>> query)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider);
    }

    private Task<T> DbAsync<T>(Func<BusinessCoreDbContext, Task<T>> query)
        => QueryAsync(services => query(services.GetRequiredService<BusinessCoreDbContext>()));

    private static int IdFrom(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!.ToString();
        return int.Parse(location[(location.LastIndexOf('/') + 1)..]);
    }

    /// <summary>得意先を作り、受注（商品を2行）して全量を出荷する。</summary>
    private async Task<(HttpClient Client, int SlipId)> ShipAsync(Customer customer)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("sales@demo.local");
        await DbAsync(async db =>
        {
            db.Customers.Add(customer);
            return await db.SaveChangesAsync();
        });
        var beans = await DbAsync(db => db.Products.Where(p => p.Code == "P-1001").Select(p => p.Id).SingleAsync());
        var filter = await DbAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());

        var (_, token) = await client.GetFormAsync("/SalesOrders/Create");
        var orderId = IdFrom(await client.PostFormAsync("/SalesOrders/Create", token, new Dictionary<string, string>
        {
            ["CustomerId"] = $"{customer.Id}",
            ["OrderDate"] = "2027-01-20",
            ["DeliveryName"] = "展示会場",
            ["Lines[0].ProductId"] = $"{beans}",
            ["Lines[0].Quantity"] = "2",
            ["Lines[0].UnitPrice"] = "2400",
            ["Lines[1].ProductId"] = $"{filter}",
            ["Lines[1].Quantity"] = "3",
            ["Lines[1].UnitPrice"] = "105",
        }));

        var (html, shipToken) = await client.GetFormAsync($"/SalesSlips/Create?orderId={orderId}");
        var rowVersion = WebUtility.HtmlDecode(
            System.Text.RegularExpressions.Regex.Match(html, "name=\"OrderRowVersion\" value=\"([^\"]+)\"").Groups[1].Value);
        var slipId = IdFrom(await client.PostFormAsync("/SalesSlips/Create", shipToken, new Dictionary<string, string>
        {
            ["OrderId"] = $"{orderId}",
            ["ShipmentDate"] = "2027-01-22",
            ["OrderRowVersion"] = rowVersion,
            ["Lines[0].OrderLineNo"] = "1",
            ["Lines[0].Quantity"] = "2",
            ["Lines[1].OrderLineNo"] = "2",
            ["Lines[1].Quantity"] = "3",
        }));
        return (client, slipId);
    }

    private Task<DeliveryNoteModel> ModelAsync(int slipId)
        => QueryAsync(services => services.GetRequiredService<DeliveryNoteService>().BuildAsync(slipId));

    /// <summary>会社の情報、得意先の名称と住所、商品コードを変える。</summary>
    private Task<int> ChangeMastersAsync(int customerId, string suffix)
        => DbAsync(async db =>
        {
            var company = await db.CompanyProfiles.FirstAsync();
            company.Name = $"新社名{suffix}";
            company.Address = $"新住所{suffix}";
            company.BankAccount = $"新しい振込先{suffix}";
            var customer = await db.Customers.SingleAsync(c => c.Id == customerId);
            customer.Name = $"改名{suffix}";
            customer.Address = $"移転先{suffix}";
            var filter = await db.Products.SingleAsync(p => p.Code.StartsWith("P-2003"));
            filter.Code = $"P-2003{suffix}";
            return await db.SaveChangesAsync();
        });

    private Task<int> CustomerIdAsync(int slipId)
        => DbAsync(db => db.SalesSlips.Where(s => s.Id == slipId).Select(s => s.CustomerId).SingleAsync());

    [Fact]
    public async Task 出荷と締めの後にマスタを変えても納品書と請求書は当時の内容で印字する()
    {
        var (_, slipId) = await ShipAsync(new Customer { Code = "T-SNAP", Name = "当時の名前", Address = "当時の住所", ClosingDayValues = [31] });
        var customerId = await CustomerIdAsync(slipId);
        var shipped = await ModelAsync(slipId);

        await ChangeMastersAsync(customerId, "A");

        var reprinted = await ModelAsync(slipId);
        Assert.Equal(shipped.Issuer, reprinted.Issuer);
        Assert.Equal(("当時の名前", "当時の住所"), (reprinted.CustomerName, reprinted.CustomerAddress));
        Assert.Equal(shipped.Lines.Select(l => l.ProductCode), reprinted.Lines.Select(l => l.ProductCode));

        // 締めは、締めた時点（改名した後）の内容を残す。
        var accounting = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await accounting.DemoLoginAsync("accounting@demo.local");
        var (_, token) = await accounting.GetFormAsync("/Receipts/Create");
        await accounting.PostFormAsync("/Invoices/Close", token, new Dictionary<string, string>
        {
            ["closingDate"] = "2027-01-31",
            ["customerIds"] = $"{customerId}",
        });
        var invoiceId = await DbAsync(db => db.Invoices.Where(i => i.CustomerId == customerId).Select(i => i.Id).SingleAsync());

        await ChangeMastersAsync(customerId, "B");

        var invoice = await QueryAsync(services => services.GetRequiredService<InvoiceService>().BuildAsync(invoiceId));
        Assert.Equal(("改名A", "移転先A"), (invoice.CustomerName, invoice.CustomerAddress));
        Assert.Equal(("新社名A", "新住所A", "新しい振込先A"), (invoice.Issuer.Name, invoice.Issuer.Address, invoice.BankAccount));

        // 内容を保存していない伝票（この機能より前の登録）は、今のマスタで印字する。
        await DbAsync(db => db.Database.ExecuteSqlAsync($"UPDATE SalesSlips SET PrintSnapshot = NULL WHERE Id = {slipId}"));
        Assert.Equal("改名B", (await ModelAsync(slipId)).CustomerName);
    }

    [Fact]
    public async Task 納品書のPDFを3枚出力する()
    {
        var (client, slipId) = await ShipAsync(new Customer { Code = "T-PDF", Name = "帳票の確認" });

        var response = await client.GetAsync(new Uri($"/SalesSlips/DeliveryNote/{slipId}", UriKind.Relative));
        var content = await response.Content.ReadAsByteArrayAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/pdf", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal("%PDF"u8.ToArray(), content[..4]);
        var text = System.Text.Encoding.Latin1.GetString(content);
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Count(text, @"/Type\s*/Page(?!s)"));
    }

    [Fact]
    public async Task 請求単位の得意先の納品書は適格請求書にしない()
    {
        var (_, slipId) = await ShipAsync(new Customer { Code = "T-INV", Name = "請求単位", TaxCalculationUnit = TaxCalculationUnit.Invoice });

        var model = await ModelAsync(slipId);

        Assert.False(model.IsQualifiedInvoice);
        Assert.Null(model.Issuer.RegistrationNumber);
        Assert.Equal((5115m, 415m, 5530m), (model.AmountExcludingTax, model.TaxAmount, model.AmountIncludingTax));
        Assert.Equal("展示会場", model.DeliveryName);
        Assert.True(model.Lines[0].IsReducedRate);
    }

    [Fact]
    public async Task 伝票単位の得意先の納品書は登録番号を載せ印影は得意先の設定に従う()
    {
        await DbAsync(async db =>
        {
            var image = SealImage.Create(Png);
            db.SealImages.Add(image);
            await db.SaveChangesAsync();
            var company = await db.CompanyProfiles.FirstAsync();
            company.SealImageId = image.Id;
            return await db.SaveChangesAsync();
        });
        var (_, slipId) = await ShipAsync(new Customer
        {
            Code = "T-SLIP", Name = "伝票単位", TaxCalculationUnit = TaxCalculationUnit.Slip,
            SealLayout = ReportSealLayout.WithStaffSeal,
        });

        var model = await ModelAsync(slipId);

        Assert.True(model.IsQualifiedInvoice);
        Assert.StartsWith("T", model.Issuer.RegistrationNumber, StringComparison.Ordinal);
        Assert.Equal(2, model.Taxes.Count);
        Assert.NotNull(model.Seals.Company);
        Assert.True(model.Seals.StaffBox);
        Assert.Null(model.Seals.Staff); // 担当者印が未登録なら空欄
    }

    [Fact]
    public async Task 赤伝で取り消した伝票の納品書は発行できない()
    {
        var (client, slipId) = await ShipAsync(new Customer { Code = "T-RED", Name = "取消" });
        var (html, token) = await client.GetFormAsync($"/SalesSlips/Details/{slipId}");
        var rowVersion = WebUtility.HtmlDecode(
            System.Text.RegularExpressions.Regex.Match(html, "name=\"rowVersion\" value=\"([^\"]+)\"").Groups[1].Value);
        await client.PostFormAsync($"/SalesSlips/Reverse/{slipId}", token, new Dictionary<string, string>
        {
            ["date"] = "2027-01-23",
            ["rowVersion"] = rowVersion,
        });

        var response = await client.GetAsync(new Uri($"/SalesSlips/DeliveryNote/{slipId}", UriKind.Relative));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }
}
