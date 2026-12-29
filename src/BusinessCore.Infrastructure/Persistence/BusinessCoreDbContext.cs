using BusinessCore.Application.Abstractions;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Integration;
using BusinessCore.Domain.Inventory;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Permissions;
using BusinessCore.Domain.Purchasing;
using BusinessCore.Domain.Sales;
using BusinessCore.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Infrastructure.Persistence;

/// <summary>アプリケーションのデータベース（ASP.NET Core Identity を含む）。</summary>
/// <param name="options">接続などの設定。</param>
public partial class BusinessCoreDbContext(DbContextOptions<BusinessCoreDbContext> options)
    : IdentityDbContext<AppUser>(options), IAppDbContext
{
    /// <inheritdoc/>
    public DbSet<Customer> Customers => Set<Customer>();

    /// <inheritdoc/>
    public DbSet<Product> Products => Set<Product>();
    /// <inheritdoc/>
    public DbSet<ProductUnit> ProductUnits => Set<ProductUnit>();

    /// <inheritdoc/>
    public DbSet<CompanyProfile> CompanyProfiles => Set<CompanyProfile>();

    /// <inheritdoc/>
    public DbSet<Account> Accounts => Set<Account>();

    /// <inheritdoc/>
    public DbSet<SalesOrder> SalesOrders => Set<SalesOrder>();

    /// <inheritdoc/>
    public DbSet<SalesSlip> SalesSlips => Set<SalesSlip>();

    /// <inheritdoc/>
    public DbSet<JournalEntry> JournalEntries => Set<JournalEntry>();

    /// <summary>月次残高。仕訳の保存時に <see cref="SaveChangesAsync(bool, CancellationToken)"/> が更新する（アプリのコードは直接は書かない）。</summary>
    public DbSet<MonthlyBalance> MonthlyBalances => Set<MonthlyBalance>();

    /// <inheritdoc/>
    public DbSet<Invoice> Invoices => Set<Invoice>();

    /// <inheritdoc/>
    public DbSet<Receipt> Receipts => Set<Receipt>();

    /// <inheritdoc/>
    public DbSet<OpeningBalance> OpeningBalances => Set<OpeningBalance>();

    /// <inheritdoc/>
    public DbSet<AllowanceProvision> AllowanceProvisions => Set<AllowanceProvision>();

    /// <inheritdoc/>
    public DbSet<AllowanceOpeningBalance> AllowanceOpeningBalances => Set<AllowanceOpeningBalance>();

    /// <inheritdoc/>
    public DbSet<PayrollPosting> PayrollPostings => Set<PayrollPosting>();

    /// <inheritdoc/>
    public DbSet<InventoryOpening> InventoryOpenings => Set<InventoryOpening>();

    /// <inheritdoc/>
    public DbSet<InventoryBalance> InventoryBalances => Set<InventoryBalance>();

    /// <inheritdoc/>
    public DbSet<PurchaseOrder> PurchaseOrders => Set<PurchaseOrder>();

    /// <inheritdoc/>
    public DbSet<Receiving> Receivings => Set<Receiving>();

    /// <inheritdoc/>
    public DbSet<PurchaseReturn> PurchaseReturns => Set<PurchaseReturn>();

    /// <inheritdoc/>
    public DbSet<SupplierInvoice> SupplierInvoices => Set<SupplierInvoice>();

    /// <inheritdoc/>
    public DbSet<InventoryMovement> InventoryMovements => Set<InventoryMovement>();

    /// <inheritdoc/>
    public DbSet<SealImage> SealImages => Set<SealImage>();

    /// <inheritdoc/>
    public DbSet<DeliveryDestination> DeliveryDestinations => Set<DeliveryDestination>();

    /// <inheritdoc/>
    public DbSet<BankBranch> BankBranches => Set<BankBranch>();

    /// <inheritdoc/>
    public DbSet<Supplier> Suppliers => Set<Supplier>();

    /// <inheritdoc/>
    public DbSet<Warehouse> Warehouses => Set<Warehouse>();

    /// <inheritdoc/>
    public DbSet<BankAccount> BankAccounts => Set<BankAccount>();

    /// <inheritdoc/>
    public DbSet<Department> Departments => Set<Department>();

    /// <inheritdoc/>
    public DbSet<Holiday> Holidays => Set<Holiday>();

    /// <inheritdoc/>
    public DbSet<LineCategory> LineCategories => Set<LineCategory>();

    /// <inheritdoc/>
    public DbSet<Employee> Employees => Set<Employee>();

    /// <inheritdoc/>
    public DbSet<DepartmentAccessRule> DepartmentAccessRules => Set<DepartmentAccessRule>();

    /// <inheritdoc/>
    public DbSet<EmployeeAccessRule> EmployeeAccessRules => Set<EmployeeAccessRule>();

    /// <inheritdoc/>
    public DbSet<ApiClient> ApiClients => Set<ApiClient>();

    /// <inheritdoc/>
    public DbSet<ApiClientAccessRule> ApiClientAccessRules => Set<ApiClientAccessRule>();

    /// <inheritdoc/>
    public DbSet<SubmissionRecord> SubmissionRecords => Set<SubmissionRecord>();

    /// <inheritdoc/>
    public DbSet<UnmatchedReceipt> UnmatchedReceipts => Set<UnmatchedReceipt>();

    /// <inheritdoc/>
    public DbSet<CustomerPayerAlias> CustomerPayerAliases => Set<CustomerPayerAlias>();

    /// <inheritdoc/>
    public DbSet<UnitOfMeasure> Units => Set<UnitOfMeasure>();

    /// <inheritdoc/>
    public DbSet<TEntity> CodeMasters<TEntity>()
        where TEntity : CodeMaster
        => Set<TEntity>();

    /// <inheritdoc/>
    public DbSet<TEntity> EntitySet<TEntity>()
        where TEntity : class
        => Set<TEntity>();

    /// <inheritdoc/>
    public void MarkModified<TEntity>(TEntity entity)
        where TEntity : AuditableEntity
        => Entry(entity).Property(e => e.UpdatedAt).IsModified = true;

    /// <inheritdoc/>
    public void SetOriginalRowVersion<TEntity>(TEntity entity, byte[] rowVersion)
        where TEntity : class
        => Entry(entity).Property("RowVersion").OriginalValue = rowVersion;

    /// <inheritdoc/>
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);

        // 数量などは小数2桁まで。単価は小数3桁、円単位の金額列は decimal(18,0) を各設定で指定する。
        configurationBuilder.Properties<decimal>().HavePrecision(18, 2);
    }

    /// <inheritdoc/>
    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.HasSequence<long>(SequenceDocumentNumberGenerator.SalesOrderSequence);
        builder.HasSequence<long>(SequenceDocumentNumberGenerator.SalesSlipSequence);
        builder.HasSequence<long>(SequenceDocumentNumberGenerator.JournalSequence);
        builder.HasSequence<long>(SequenceDocumentNumberGenerator.InvoiceSequence);
        builder.HasSequence<long>(SequenceDocumentNumberGenerator.ReceiptSequence);
        builder.HasSequence<long>(SequenceDocumentNumberGenerator.InventoryOpeningSequence);
        builder.HasSequence<long>(SequenceDocumentNumberGenerator.PurchaseOrderSequence);
        builder.HasSequence<long>(SequenceDocumentNumberGenerator.ReceivingSequence);
        builder.HasSequence<long>(SequenceDocumentNumberGenerator.PurchaseReturnSequence);
        builder.HasSequence<long>(SequenceDocumentNumberGenerator.SupplierInvoiceSequence);
        builder.ApplyConfigurationsFromAssembly(typeof(BusinessCoreDbContext).Assembly);
    }
}
