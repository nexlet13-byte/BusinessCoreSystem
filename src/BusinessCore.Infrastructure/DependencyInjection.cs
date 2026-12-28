using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Accounting;
using BusinessCore.Application.Inventory;
using BusinessCore.Application.Reports;
using BusinessCore.Infrastructure.Addresses;
using BusinessCore.Infrastructure.Reports;
using BusinessCore.Infrastructure.Identity;
using BusinessCore.Infrastructure.Persistence;
using BusinessCore.Infrastructure.Persistence.Seed;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.Infrastructure;

/// <summary>インフラ層のサービス登録。</summary>
public static class DependencyInjection
{
    /// <summary>接続文字列の名前。</summary>
    public const string ConnectionStringName = "BusinessCore";

    /// <summary>インフラ層のサービスを登録する。</summary>
    /// <param name="services">サービスの登録先。</param>
    /// <param name="configuration">アプリの設定。</param>
    /// <returns>続けて登録できるように、引数の services を返す。</returns>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException($"接続文字列 '{ConnectionStringName}' が設定されていません。");

        services.AddScoped<AuditInterceptor>();
        services.AddDbContext<BusinessCoreDbContext>((sp, options) =>
        {
            options.UseSqlServer(connectionString, sql =>
            {
                // Azure SQL Database（サーバーレス）は自動一時停止から復帰するまで接続に失敗することがあるため再試行する。
                sql.EnableRetryOnFailure(maxRetryCount: 6, maxRetryDelay: TimeSpan.FromSeconds(10), errorNumbersToAdd: null);
            });
            options.AddInterceptors(sp.GetRequiredService<AuditInterceptor>());
            options.ReplaceService<IMigrationsSqlGenerator, NoForeignKeyMigrationsSqlGenerator>();
        });
        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<BusinessCoreDbContext>());
        services.AddScoped<IDocumentNumberGenerator, SequenceDocumentNumberGenerator>();
        services.AddScoped<IInventoryLedger, InventoryLedger>();
        services.AddScoped<IMonthlyBalanceMaintenance, MonthlyBalanceMaintenance>();
        services.AddScoped<IInventoryMaintenance, InventoryMaintenance>();
        services.AddScoped<IUserDirectory, UserDirectory>();
        services.AddSingleton<IPostalAddressLookup, PostalAddressLookup>();
        services.AddSingleton<IDeliveryNoteRenderer, DeliveryNoteRenderer>();
        services.AddSingleton<IInvoiceRenderer, InvoiceRenderer>();
        services.AddSingleton<IReceivableBalanceRenderer, ReceivableBalanceRenderer>();
        services.AddSingleton<IReceivableAgingRenderer, ReceivableAgingRenderer>();
        services.AddSingleton<IReceiptBalanceListRenderer, ReceiptBalanceListRenderer>();
        services.AddSingleton<IReceiptDetailListRenderer, ReceiptDetailListRenderer>();
        services.AddSingleton<IReceiptSummaryRenderer, ReceiptSummaryRenderer>();
        services.AddSingleton<IInvoiceSummaryRenderer, InvoiceSummaryRenderer>();
        services.AddSingleton<ISalesSummaryRenderer, SalesSummaryRenderer>();
        services.AddSingleton<ISalesDetailListRenderer, SalesDetailListRenderer>();
        services.AddSingleton<IOrderBacklogRenderer, OrderBacklogRenderer>();
        services.AddSingleton<ICustomerLedgerRenderer, CustomerLedgerRenderer>();

        services
            .AddIdentity<AppUser, IdentityRole>(options =>
            {
                options.Password.RequiredLength = 10;
                options.User.RequireUniqueEmail = true;
                options.Lockout.MaxFailedAccessAttempts = 5;
            })
            .AddEntityFrameworkStores<BusinessCoreDbContext>()
            .AddClaimsPrincipalFactory<AppClaimsPrincipalFactory>()
            .AddDefaultTokenProviders();

        services.AddScoped<DataSeeder>();
        services.AddTransient<DemoDataSeeder>();
        return services;
    }
}
