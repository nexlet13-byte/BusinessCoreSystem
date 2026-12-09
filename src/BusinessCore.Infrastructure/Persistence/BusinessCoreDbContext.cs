using BusinessCore.Application.Abstractions;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Permissions;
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
    public DbSet<ProductUnit> ProductUnits => Set<ProductUnit>();

    public DbSet<CompanyProfile> CompanyProfiles => Set<CompanyProfile>();

    public DbSet<Account> Accounts => Set<Account>();

    public DbSet<SalesOrder> SalesOrders => Set<SalesOrder>();

    public DbSet<SalesSlip> SalesSlips => Set<SalesSlip>();

    public DbSet<JournalEntry> JournalEntries => Set<JournalEntry>();

    public DbSet<Invoice> Invoices => Set<Invoice>();

    public DbSet<Receipt> Receipts => Set<Receipt>();

    public DbSet<SealImage> SealImages => Set<SealImage>();

    public DbSet<DeliveryDestination> DeliveryDestinations => Set<DeliveryDestination>();

    public DbSet<Department> Departments => Set<Department>();

    public DbSet<Holiday> Holidays => Set<Holiday>();

    public DbSet<LineCategory> LineCategories => Set<LineCategory>();

    public DbSet<Employee> Employees => Set<Employee>();

    public DbSet<DepartmentAccessRule> DepartmentAccessRules => Set<DepartmentAccessRule>();

    public DbSet<EmployeeAccessRule> EmployeeAccessRules => Set<EmployeeAccessRule>();

    public DbSet<SubmissionRecord> SubmissionRecords => Set<SubmissionRecord>();

    public DbSet<UnitOfMeasure> Units => Set<UnitOfMeasure>();

    public DbSet<TEntity> CodeMasters<TEntity>()
        where TEntity : CodeMaster
        => Set<TEntity>();

    public DbSet<TEntity> EntitySet<TEntity>()
        where TEntity : class
        => Set<TEntity>();

    public void MarkModified<TEntity>(TEntity entity)
        where TEntity : AuditableEntity
        => Entry(entity).Property(e => e.UpdatedAt).IsModified = true;

    public void SetOriginalRowVersion<TEntity>(TEntity entity, byte[] rowVersion)
        where TEntity : class
        => Entry(entity).Property("RowVersion").OriginalValue = rowVersion;

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);

        // 数量などは小数2桁まで。単価は小数3桁、円単位の金額列は decimal(18,0) を各設定で指定する。
        configurationBuilder.Properties<decimal>().HavePrecision(18, 2);
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.HasSequence<long>(SequenceDocumentNumberGenerator.SalesOrderSequence);
        builder.HasSequence<long>(SequenceDocumentNumberGenerator.SalesSlipSequence);
        builder.HasSequence<long>(SequenceDocumentNumberGenerator.JournalSequence);
        builder.HasSequence<long>(SequenceDocumentNumberGenerator.InvoiceSequence);
        builder.HasSequence<long>(SequenceDocumentNumberGenerator.ReceiptSequence);
        builder.ApplyConfigurationsFromAssembly(typeof(BusinessCoreDbContext).Assembly);
    }
}
