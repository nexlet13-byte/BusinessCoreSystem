using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Permissions;
using BusinessCore.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Abstractions;

/// <summary>
/// アプリケーション層から見たデータベース。
/// EF Core の DbSet を直接使うが、SQL Server 固有の実装は Infrastructure に閉じ込める。
/// </summary>
public interface IAppDbContext
{
    DbSet<Customer> Customers { get; }

    DbSet<Product> Products { get; }
    DbSet<ProductUnit> ProductUnits { get; }

    DbSet<CompanyProfile> CompanyProfiles { get; }

    DbSet<Account> Accounts { get; }

    DbSet<SalesOrder> SalesOrders { get; }

    DbSet<SalesSlip> SalesSlips { get; }

    DbSet<JournalEntry> JournalEntries { get; }

    DbSet<Invoice> Invoices { get; }

    DbSet<Receipt> Receipts { get; }

    DbSet<SealImage> SealImages { get; }

    DbSet<DeliveryDestination> DeliveryDestinations { get; }

    DbSet<Department> Departments { get; }

    DbSet<Holiday> Holidays { get; }

    DbSet<LineCategory> LineCategories { get; }

    DbSet<Employee> Employees { get; }

    DbSet<DepartmentAccessRule> DepartmentAccessRules { get; }

    DbSet<EmployeeAccessRule> EmployeeAccessRules { get; }

    DbSet<SubmissionRecord> SubmissionRecords { get; }

    DbSet<UnitOfMeasure> Units { get; }

    /// <summary>共通の処理で、型を指定してマスタを扱う。</summary>
    DbSet<TEntity> CodeMasters<TEntity>()
        where TEntity : CodeMaster;

    /// <summary>子の明細だけが変わった場合でも、親を更新対象にして行バージョンを進める。</summary>
    DbSet<TEntity> EntitySet<TEntity>()
        where TEntity : class;

    void MarkModified<TEntity>(TEntity entity)
        where TEntity : AuditableEntity;

    /// <summary>楽観ロック用に、画面から戻ってきた行バージョンを元の値として設定する。</summary>
    void SetOriginalRowVersion<TEntity>(TEntity entity, byte[] rowVersion)
        where TEntity : class;

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
