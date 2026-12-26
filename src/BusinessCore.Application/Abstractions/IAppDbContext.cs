using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Integration;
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
    /// <summary>得意先。</summary>
    DbSet<Customer> Customers { get; }

    /// <summary>商品。</summary>
    DbSet<Product> Products { get; }
    /// <summary>商品の販売単位。</summary>
    DbSet<ProductUnit> ProductUnits { get; }

    /// <summary>自社情報。</summary>
    DbSet<CompanyProfile> CompanyProfiles { get; }

    /// <summary>勘定科目。</summary>
    DbSet<Account> Accounts { get; }

    /// <summary>受注。</summary>
    DbSet<SalesOrder> SalesOrders { get; }

    /// <summary>出荷・売上伝票。</summary>
    DbSet<SalesSlip> SalesSlips { get; }

    /// <summary>仕訳。</summary>
    DbSet<JournalEntry> JournalEntries { get; }

    /// <summary>月次残高（仕訳の集計。読み取り専用で、更新は仕訳を保存するときに自動で行われる）。</summary>
    DbSet<MonthlyBalance> MonthlyBalances { get; }

    /// <summary>請求書。</summary>
    DbSet<Invoice> Invoices { get; }

    /// <summary>入金。</summary>
    DbSet<Receipt> Receipts { get; }

    /// <summary>得意先の開始残高。</summary>
    DbSet<OpeningBalance> OpeningBalances { get; }

    /// <summary>貸倒引当金の設定。</summary>
    DbSet<AllowanceProvision> AllowanceProvisions { get; }

    /// <summary>貸倒引当金の開始残高。</summary>
    DbSet<AllowanceOpeningBalance> AllowanceOpeningBalances { get; }

    /// <summary>電子印の画像。</summary>
    DbSet<SealImage> SealImages { get; }

    /// <summary>納入先。</summary>
    DbSet<DeliveryDestination> DeliveryDestinations { get; }

    /// <summary>銀行（支店）マスタ。</summary>
    DbSet<BankBranch> BankBranches { get; }

    /// <summary>仕入先マスタ。</summary>
    DbSet<Supplier> Suppliers { get; }

    /// <summary>倉庫マスタ。</summary>
    DbSet<Warehouse> Warehouses { get; }

    /// <summary>自社の銀行口座マスタ。</summary>
    DbSet<BankAccount> BankAccounts { get; }

    /// <summary>部署。</summary>
    DbSet<Department> Departments { get; }

    /// <summary>休日。</summary>
    DbSet<Holiday> Holidays { get; }

    /// <summary>明細の区分。</summary>
    DbSet<LineCategory> LineCategories { get; }

    /// <summary>社員。</summary>
    DbSet<Employee> Employees { get; }

    /// <summary>部署の権限。</summary>
    DbSet<DepartmentAccessRule> DepartmentAccessRules { get; }

    /// <summary>社員の権限の上書き。</summary>
    DbSet<EmployeeAccessRule> EmployeeAccessRules { get; }

    /// <summary>連携用アカウント。</summary>
    DbSet<ApiClient> ApiClients { get; }

    /// <summary>連携用アカウントの権限。</summary>
    DbSet<ApiClientAccessRule> ApiClientAccessRules { get; }

    /// <summary>登録の送信の記録。</summary>
    DbSet<SubmissionRecord> SubmissionRecords { get; }

    /// <summary>未消込の入金。</summary>
    DbSet<UnmatchedReceipt> UnmatchedReceipts { get; }

    /// <summary>振込名義。</summary>
    DbSet<CustomerPayerAlias> CustomerPayerAliases { get; }

    /// <summary>単位。</summary>
    DbSet<UnitOfMeasure> Units { get; }

    /// <summary>共通の処理で、型を指定してマスタを扱う。</summary>
    /// <typeparam name="TEntity">マスタの型。</typeparam>
    /// <returns>指定した型のマスタ。</returns>
    DbSet<TEntity> CodeMasters<TEntity>()
        where TEntity : CodeMaster;

    /// <summary>子の明細だけが変わった場合でも、親を更新対象にして行バージョンを進める。</summary>
    /// <typeparam name="TEntity">エンティティの型。</typeparam>
    /// <returns>指定した型の DbSet。</returns>
    DbSet<TEntity> EntitySet<TEntity>()
        where TEntity : class;

    /// <summary>エンティティを更新対象にする。</summary>
    /// <typeparam name="TEntity">エンティティの型。</typeparam>
    /// <param name="entity">対象のエンティティ。</param>
    void MarkModified<TEntity>(TEntity entity)
        where TEntity : AuditableEntity;

    /// <summary>楽観ロック用に、画面から戻ってきた行バージョンを元の値として設定する。</summary>
    /// <typeparam name="TEntity">エンティティの型。</typeparam>
    /// <param name="entity">対象のエンティティ。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    void SetOriginalRowVersion<TEntity>(TEntity entity, byte[] rowVersion)
        where TEntity : class;

    /// <summary>変更を保存する。</summary>
    /// <param name="cancellationToken">キャンセル通知。</param>
    /// <returns>保存した件数。</returns>
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
