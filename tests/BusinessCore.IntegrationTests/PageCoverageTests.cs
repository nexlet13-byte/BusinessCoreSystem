using System.Net;
using BusinessCore.Infrastructure.Persistence;
using BusinessCore.Infrastructure.Persistence.Seed;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>
/// 管理者で、すべての一覧・詳細・入力画面を検索条件ごとに開き、描画で落ちないことを確かめる。
/// デモデータ（受注・伝票・請求・入金）があるので、データのある状態の画面が描画される。
/// </summary>
public class PageCoverageTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>, IAsyncLifetime
{
    public async Task InitializeAsync()
    {
        // デモデータ（受注・伝票・請求・入金）を作る。何度呼んでも一度しか作られない。
        await Factory.Services.GetRequiredService<DemoDataSeeder>().SeedAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<HttpClient> ClientAsync(string userName = "admin@demo.local")
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync(userName);
        return client;
    }

    private static async Task OpenAsync(HttpClient client, string url)
    {
        var response = await client.GetAsync(new Uri(url, UriKind.Relative));
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url} → {(int)response.StatusCode}");
    }

    /// <summary>状態によっては開けず（編集できない等）、一覧や詳細に戻される画面。</summary>
    private static async Task OpenOrRedirectAsync(HttpClient client, string url)
    {
        var response = await client.GetAsync(new Uri(url, UriKind.Relative));
        Assert.True(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Redirect, $"{url} → {(int)response.StatusCode}");
    }

    [Fact]
    public async Task マスタの一覧と入力画面を開ける()
    {
        var client = await ClientAsync();
        var customerId = await DbAsync(db => db.Customers.Select(c => c.Id).FirstAsync());
        var destinationId = await DbAsync(db => db.DeliveryDestinations.Select(d => d.Id).FirstAsync());
        var employeeId = await DbAsync(db => db.Employees.Select(e => e.Id).FirstAsync());
        var departmentId = await DbAsync(db => db.Departments.Select(d => d.Id).FirstAsync());
        var unitId = await DbAsync(db => db.Units.Select(d => d.Id).FirstAsync());
        var categoryId = await DbAsync(db => db.LineCategories.Select(d => d.Id).FirstAsync());
        var holidayId = await DbAsync(db => db.Holidays.Select(d => d.Id).FirstAsync());
        var productId = await DbAsync(db => db.Products.Select(d => d.Id).FirstAsync());
        var branchId = await DbAsync(db => db.BankBranches.Select(b => b.Id).FirstAsync());
        var accountId = await DbAsync(db => db.BankAccounts.Select(a => a.Id).FirstAsync());
        var supplierId = await DbAsync(db => db.Suppliers.Select(a => a.Id).FirstAsync());
        var warehouseId = await DbAsync(db => db.Warehouses.Select(a => a.Id).FirstAsync());

        foreach (var url in new[]
        {
            "/", "/Home/Error",
            "/Customers", "/Customers?keyword=%E3%81%AE&includeInactive=true&page=2", "/Customers/Create", $"/Customers/Edit/{customerId}",
            "/Products", "/Products?keyword=P&includeInactive=true", "/Products/Create", $"/Products/Edit/{productId}",
            "/DeliveryDestinations", "/DeliveryDestinations?keyword=a&customerCode=C0001&includeInactive=true",
            "/DeliveryDestinations/Create", $"/DeliveryDestinations/Edit/{destinationId}",
            "/Employees", "/Employees?keyword=a&includeInactive=true", "/Employees/Create", $"/Employees/Edit/{employeeId}",
            "/Departments", "/Departments?keyword=a&includeInactive=true", "/Departments/Create", $"/Departments/Edit/{departmentId}",
            "/Units", "/Units?includeInactive=true", "/Units/Create", $"/Units/Edit/{unitId}",
            "/LineCategories", "/LineCategories/Create", $"/LineCategories/Edit/{categoryId}",
            "/Holidays", "/Holidays?year=2027", "/Holidays/Create", $"/Holidays/Edit/{holidayId}",
            "/BankBranches", "/BankBranches?keyword=%E4%B8%89%E8%8F%B1&includeInactive=true", "/BankBranches/Create", $"/BankBranches/Edit/{branchId}",
            "/BankAccounts", "/BankAccounts?keyword=B01&includeInactive=true", "/BankAccounts/Create", $"/BankAccounts/Edit/{accountId}",
            "/Suppliers", "/Suppliers?keyword=S0&includeInactive=true", "/Suppliers/Create", $"/Suppliers/Edit/{supplierId}",
            "/Warehouses", "/Warehouses?keyword=W0&includeInactive=true", "/Warehouses/Create", $"/Warehouses/Edit/{warehouseId}",
            "/Accounts", "/Company/Edit", "/MySeal",
            "/Permissions", "/Account/AccessDenied", "/Account/Login",
        })
        {
            await OpenAsync(client, url);
        }
    }

    [Fact]
    public async Task 受注と伝票と請求と入金の一覧と詳細を開ける()
    {
        var client = await ClientAsync();
        var orderIds = await DbAsync(db => db.SalesOrders.Select(o => o.Id).ToListAsync());
        var slipIds = await DbAsync(db => db.SalesSlips.Select(s => s.Id).ToListAsync());
        var invoiceIds = await DbAsync(db => db.Invoices.Select(i => i.Id).ToListAsync());
        var receiptIds = await DbAsync(db => db.Receipts.Select(r => r.Id).ToListAsync());
        Assert.NotEmpty(orderIds);
        Assert.NotEmpty(slipIds);
        Assert.NotEmpty(invoiceIds);
        Assert.NotEmpty(receiptIds);

        foreach (var url in new[]
        {
            "/SalesOrders", "/SalesOrders?searched=true", "/SalesOrders?searched=true&orderNumber=1&customerCode=C0001&status=1&from=2020-01-01&to=2030-12-31&deliveryName=a&page=2",
            "/SalesOrders/Create",
            "/SalesSlips", "/SalesSlips?searched=true", "/SalesSlips?searched=true&slipNumber=1&orderNumber=1&customerCode=C0001&status=1&from=2020-01-01&to=2030-12-31",
            "/SalesSlips/Direct", "/SalesSlips/Create?orderNumber=none",
            "/Invoices", "/Invoices?invoiceNumber=1&customerCode=C0001&from=2020-01-01&to=2030-12-31", "/Invoices/Closing",
            "/Invoices/Closing?closingDate=2027-01-31&customerCodeFrom=C0001&customerCodeTo=C0003", "/Invoices/Closed?ids=1",
            "/OpeningBalances", "/OpeningBalances/Create", "/OpeningBalances/Import",
            "/ReceivableBalances", "/ReceivableBalances?month=2027-01&staffCode=E002&customerCodeFrom=C0001&customerCodeTo=C0003&subtotals=true",
            "/ReceivableBalances/Csv?month=2027-01", "/ReceivableBalances/Pdf?month=2027-01&subtotals=true",
            "/ReceivableAging", "/ReceivableAging?month=2027-01&staffCode=E002&customerCodeFrom=C0001&customerCodeTo=C0003&subtotals=true",
            "/ReceivableAging/Csv?month=2027-01", "/ReceivableAging/Pdf?month=2027-01&subtotals=true",
            "/ReceiptBalanceList", "/ReceiptBalanceList?searched=true&asOf=2027-01-31&staffCode=E002&customerCodeFrom=C0001&customerCodeTo=C0003&sort=Overdue&overdueOnly=true&subtotals=true",
            "/ReceiptDetails", "/ReceiptDetails?from=2020-01-01&to=2030-12-31&sort=Category&behavior=BankTransfer&page=2&staffCode=E002&customerCodeFrom=C0001&customerCodeTo=C0003",
            "/ReceiptDetails/Csv?from=2020-01-01&to=2030-12-31&sort=Customer", "/ReceiptDetails/Pdf?from=2020-01-01&to=2030-12-31&sort=Category",
            "/ReceiptSummary", "/ReceiptSummary?from=2020-01-01&to=2030-12-31&first=Customer&second=Category&compare=true&staffCode=E002&customerCodeFrom=C0001&customerCodeTo=C0003",
            "/ReceiptSummary/Csv?from=2020-01-01&to=2030-12-31&first=Month&second=BankAccount", "/ReceiptSummary/Pdf?from=2020-01-01&to=2030-12-31&first=Staff&compare=true",
            "/ReceiptBalanceList/Csv?asOf=2027-01-31", "/ReceiptBalanceList/Pdf?asOf=2027-01-31&subtotals=true",
            "/AllowanceProvisions", "/AllowanceProvisions/Create", "/AllowanceProvisions/Opening",
            "/MonthlyBalanceRebuild",
            "/SalesSummary", "/SalesSummary?from=2020-01-01&to=2030-12-31&first=Customer&second=Product&staffCode=E002&customerCodeFrom=C0001&customerCodeTo=C0003",
            "/SalesSummary/Csv?from=2020-01-01&to=2030-12-31&first=Month&second=Staff", "/SalesSummary/Pdf?from=2020-01-01&to=2030-12-31&first=Day",
            "/SalesSummary/Pdf?from=2020-01-01&to=2030-12-31&first=Department&second=Product",
            "/SalesSummary?from=2020-01-01&to=2030-12-31&first=Month&second=Customer&compare=true", "/SalesSummary/Csv?from=2020-01-01&to=2030-12-31&first=Product&compare=true",
            "/SalesSummary/Pdf?from=2020-01-01&to=2030-12-31&first=Customer&second=Product&compare=true",
            "/SalesDetails", "/SalesDetails?from=2020-01-01&to=2030-12-31&sort=CustomerProduct&page=2&staffCode=E002&customerCodeFrom=C0001&customerCodeTo=C0003&productCode=P-1001",
            "/SalesDetails/Csv?from=2020-01-01&to=2030-12-31&sort=Product", "/SalesDetails/Pdf?from=2020-01-01&to=2030-12-31&sort=CustomerProduct",
            "/OrderBacklog", "/OrderBacklog?from=2020-01-01&to=2030-12-31&sort=CustomerProduct&page=2&staffCode=E002&customerCodeFrom=C0001&customerCodeTo=C0003&productCode=P-1001&overdueOnly=true",
            "/OrderBacklog/Csv?sort=Delivery", "/OrderBacklog/Pdf?sort=Product&overdueOnly=true",
            "/InvoiceSummary", "/InvoiceSummary?from=2020-01-01&to=2030-12-31&staffCode=E002&customerCodeFrom=C0001&customerCodeTo=C0003&subtotals=true&excludeZero=true",
            "/InvoiceSummary/Csv?from=2020-01-01&to=2030-12-31", "/InvoiceSummary/Pdf?from=2020-01-01&to=2030-12-31&subtotals=true",
            "/CustomerLedgers", "/CustomerLedgers?from=2020-01-01&to=2030-12-31&staffCode=E002&customerCodeFrom=C0001&customerCodeTo=C0003&show=C0001", "/CustomerLedgers?from=2020-01-01&to=2030-12-31&unit=customer",
            "/CustomerLedgers/Csv?from=2020-01-01&to=2030-12-31", "/CustomerLedgers/Pdf?from=2020-01-01&to=2030-12-31",
            "/PurchaseOrders", "/PurchaseOrders?searched=true&supplierCode=S0001&from=2020-01-01&to=2030-12-31", "/PurchaseOrders/Create",
            "/ReceiptSchedule", "/ReceiptSchedule?searched=true&to=2030-12-31",
            "/Receivings", "/Receivings?searched=true&supplierCode=S0001&from=2020-01-01&to=2030-12-31", "/Receivings/Create",
            "/Receipts", "/Receipts?searched=true", "/Receipts?searched=true&customerCode=C0001&from=2020-01-01&to=2030-12-31", "/Receipts/Create",
            "/GeneralLedger", "/GeneralLedger?accountCode=1130&customerCode=C0001&from=2020-01-01&to=2030-12-31",
            "/Journals", "/Journals?searched=true&from=2020-01-01&to=2030-12-31",
            "/TrialBalance", "/TrialBalance?from=2020-01-01&to=2030-12-31",
        })
        {
            await OpenAsync(client, url);
        }

        foreach (var id in orderIds)
        {
            await OpenAsync(client, $"/SalesOrders/Details/{id}");
            await OpenOrRedirectAsync(client, $"/SalesOrders/Edit/{id}");
            var response = await client.GetAsync(new Uri($"/SalesSlips/Create?orderId={id}", UriKind.Relative));
            Assert.True(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Redirect);
        }

        foreach (var id in slipIds)
        {
            await OpenAsync(client, $"/SalesSlips/Details/{id}");
            await OpenOrRedirectAsync(client, $"/SalesSlips/Correct/{id}");
            var note = await client.GetAsync(new Uri($"/SalesSlips/DeliveryNote/{id}", UriKind.Relative));
            Assert.True(note.StatusCode is HttpStatusCode.OK or HttpStatusCode.Redirect);
        }

        foreach (var id in invoiceIds)
        {
            await OpenAsync(client, $"/Invoices/Details/{id}");
            await OpenAsync(client, $"/Invoices/Pdf/{id}");
        }

        foreach (var id in receiptIds)
        {
            await OpenAsync(client, $"/Receipts/Details/{id}");
        }

        var journal = await DbAsync(db => db.JournalEntries.Select(j => j.EntryNumber).FirstAsync());
        await OpenAsync(client, $"/Journals/Entry?number={journal}");
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/Journals/Entry?number=none", UriKind.Relative))).StatusCode);
    }

    [Fact]
    public async Task 存在しないデータは見つかりませんと返す()
    {
        var client = await ClientAsync();

        foreach (var url in new[]
        {
            "/Customers/Edit/999999", "/Products/Edit/999999", "/DeliveryDestinations/Edit/999999", "/Employees/Edit/999999",
            "/Departments/Edit/999999", "/BankBranches/Edit/999999", "/Suppliers/Edit/999999", "/Warehouses/Edit/999999", "/BankAccounts/Edit/999999", "/Units/Edit/999999", "/LineCategories/Edit/999999", "/Holidays/Edit/999999",
            "/SalesOrders/Details/999999", "/SalesSlips/Details/999999", "/Invoices/Details/999999", "/Receipts/Details/999999", "/PurchaseOrders/Details/999999", "/Receivings/Details/999999",
            "/Permissions/Department/999999", "/Permissions/Employee/999999", "/Seals/Image/999999",
        })
        {
            var response = await client.GetAsync(new Uri(url, UriKind.Relative));
            Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{url} → {(int)response.StatusCode}");
        }
    }
}
