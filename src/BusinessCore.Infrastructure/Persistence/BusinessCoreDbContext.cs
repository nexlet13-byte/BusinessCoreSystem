using BusinessCore.Application.Abstractions;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Infrastructure.Persistence;

public class BusinessCoreDbContext(DbContextOptions<BusinessCoreDbContext> options)
    : IdentityDbContext<AppUser>(options), IAppDbContext
{
    public DbSet<Customer> Customers => Set<Customer>();

    public DbSet<Product> Products => Set<Product>();

    public DbSet<CompanyProfile> CompanyProfiles => Set<CompanyProfile>();

    public DbSet<Account> Accounts => Set<Account>();

    public DbSet<SalesOrder> SalesOrders => Set<SalesOrder>();

    public DbSet<SealImage> SealImages => Set<SealImage>();

    public DbSet<StaffSeal> StaffSeals => Set<StaffSeal>();

    public void MarkModified<TEntity>(TEntity entity)
        where TEntity : AuditableEntity
        => Entry(entity).Property(e => e.UpdatedAt).IsModified = true;

    public void SetOriginalRowVersion<TEntity>(TEntity entity, byte[] rowVersion)
        where TEntity : class
        => Entry(entity).Property("RowVersion").OriginalValue = rowVersion;

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);

        // 単価などは小数2桁まで。円単位の金額列は各設定で decimal(18,0) を指定する。
        configurationBuilder.Properties<decimal>().HavePrecision(18, 2);
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.HasSequence<long>(SequenceDocumentNumberGenerator.SalesOrderSequence);
        builder.ApplyConfigurationsFromAssembly(typeof(BusinessCoreDbContext).Assembly);
    }
}
