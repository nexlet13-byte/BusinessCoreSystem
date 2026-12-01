using BusinessCore.Application.Abstractions;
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

public static class DependencyInjection
{
    public const string ConnectionStringName = "BusinessCore";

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
        services.AddScoped<IUserDirectory, UserDirectory>();
        services.AddSingleton<IPostalAddressLookup, PostalAddressLookup>();
        services.AddSingleton<IDeliveryNoteRenderer, DeliveryNoteRenderer>();
        services.AddSingleton<IInvoiceRenderer, InvoiceRenderer>();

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
