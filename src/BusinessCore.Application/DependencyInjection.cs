using BusinessCore.Application.Accounting;
using BusinessCore.Application.Billing;
using BusinessCore.Application.Common;
using BusinessCore.Application.Home;
using BusinessCore.Application.Integration;
using BusinessCore.Application.Inventory;
using BusinessCore.Application.Lookup;
using BusinessCore.Application.Masters.BankAccounts;
using BusinessCore.Application.Masters.BankBranches;
using BusinessCore.Application.Masters.Suppliers;
using BusinessCore.Application.Masters.Warehouses;
using BusinessCore.Application.Masters.CodeMasters;
using BusinessCore.Application.Masters.Company;
using BusinessCore.Application.Masters.Customers;
using BusinessCore.Application.Masters.DeliveryDestinations;
using BusinessCore.Application.Masters.Employees;
using BusinessCore.Application.Masters.Holidays;
using BusinessCore.Application.Masters.LineCategories;
using BusinessCore.Application.Masters.Products;
using BusinessCore.Application.Purchasing;
using BusinessCore.Application.Reports;
using BusinessCore.Application.Sales;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.Application;

/// <summary>アプリケーション層のサービス登録。</summary>
public static class DependencyInjection
{
    /// <summary>アプリケーション層のサービスを登録する。</summary>
    /// <param name="services">サービスの登録先。</param>
    /// <returns>続けて登録できるように、引数の <paramref name="services"/> を返す。</returns>
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<CustomerService>();
        services.AddScoped<ProductService>();
        services.AddScoped<EmployeeService>();
        services.AddScoped<HolidayService>();
        services.AddScoped<LineCategoryService>();
        services.AddScoped<DeliveryDestinationService>();
        services.AddScoped<BankBranchService>();
        services.AddScoped<SupplierService>();
        services.AddScoped<WarehouseService>();
        services.AddScoped<BankAccountService>();
        services.AddScoped(typeof(CodeMasterService<>));
        services.AddScoped<CompanyProfileService>();
        services.AddScoped<Permissions.PermissionService>();
        services.AddScoped<Masters.ActivationService>();
        services.AddScoped<ApiClientService>();
        services.AddScoped<ApiTokenValidator>();
        services.AddScoped<Permissions.PermissionAdminService>();
        services.AddScoped<AccountService>();
        services.AddScoped<LineSpecBuilder>();
        services.AddScoped<SubmissionGuard>();
        services.AddScoped<SalesOrderService>();
        services.AddScoped<SalesPosting>();
        services.AddScoped<SalesInventoryService>();
        services.AddScoped<SalesSlipQueryService>();
        services.AddScoped<SalesDetailCsvService>();
        services.AddScoped<ShipmentService>();
        services.AddScoped<DirectSaleService>();
        services.AddScoped<SalesSlipService>();
        services.AddScoped<JournalService>();
        services.AddScoped<FiscalCalendar>();
        services.AddScoped<LedgerService>();
        services.AddScoped<PrintSnapshotFactory>();
        services.AddScoped<DeliveryNoteService>();
        services.AddScoped<ReceiptService>();
        services.AddScoped<ReceiptReferenceService>();
        services.AddScoped<UnmatchedReceiptService>();
        services.AddScoped<OpeningBalanceService>();
        services.AddScoped<ClosingService>();
        services.AddScoped<InvoiceService>();
        services.AddScoped<ReceivableBalanceService>();
        services.AddScoped<ReceivableAgingService>();
        services.AddScoped<ReceiptBalanceListService>();
        services.AddScoped<ReceiptDetailListService>();
        services.AddScoped<ReceiptSummaryService>();
        services.AddScoped<AllowanceProvisionService>();
        services.AddScoped<AllowanceOpeningBalanceService>();
        services.AddScoped<PayrollJournalService>();
        services.AddScoped<InventoryOpeningService>();
        services.AddScoped<InventoryService>();
        services.AddScoped<PurchaseOrderService>();
        services.AddScoped<ReceivingService>();
        services.AddScoped<SupplierInvoiceService>();
        services.AddScoped<PurchaseReturnService>();
        services.AddScoped<InventoryMovementService>();
        services.AddScoped<InvoiceSummaryService>();
        services.AddScoped<SalesSummaryService>();
        services.AddScoped<SalesDashboardService>();
        services.AddScoped<SalesDetailListService>();
        services.AddScoped<OrderBacklogService>();
        services.AddScoped<HomeDashboardService>();
        services.AddScoped<CustomerLedgerService>();
        services.AddScoped<PaymentDueEstimator>();
        services.AddScoped<CustomerBalanceService>();
        services.AddScoped<MasterLookupService>();
        services.AddScoped<SealService>();
        return services;
    }
}
