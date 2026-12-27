using BusinessCore.Domain.Masters;
using BusinessCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>
/// 結合テストの共通の土台。アプリ全体を起動したファクトリを持ち、
/// サービスやデータベースを、テストごとに新しいスコープで使うための部品を提供する。
/// </summary>
/// <param name="factory">アプリ全体を起動するテスト用ファクトリ。</param>
public abstract class IntegrationTestBase(BusinessCoreWebFactory factory)
{
    /// <summary>アプリ全体を起動するテスト用ファクトリ。</summary>
    protected BusinessCoreWebFactory Factory { get; } = factory;

    /// <summary>新しいスコープを作り、そのサービスを使って処理を実行する。</summary>
    /// <typeparam name="T">処理の結果の型。</typeparam>
    /// <param name="action">サービスの提供元を受け取る処理。</param>
    /// <returns>処理の結果。</returns>
    protected async Task<T> WithAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    /// <summary>新しいスコープを作り、データベースに対して処理を実行する。</summary>
    /// <typeparam name="T">処理の結果の型。</typeparam>
    /// <param name="query">データベースを受け取る処理。</param>
    /// <returns>処理の結果。</returns>
    protected Task<T> DbAsync<T>(Func<BusinessCoreDbContext, Task<T>> query)
        => WithAsync(sp => query(sp.GetRequiredService<BusinessCoreDbContext>()));

    /// <summary>相殺の入金で使う仕入先の Id を返す（なければ作る）。</summary>
    /// <param name="code">仕入先コード。</param>
    /// <returns>仕入先の Id。</returns>
    protected Task<int> SupplierIdAsync(string code = "T-SUP")
        => DbAsync(async db =>
        {
            if (await db.Suppliers.Where(s => s.Code == code).Select(s => (int?)s.Id).FirstOrDefaultAsync() is { } id)
            {
                return id;
            }

            var supplier = new Supplier { Code = code, Name = $"テスト仕入先{code}" };
            db.Suppliers.Add(supplier);
            await db.SaveChangesAsync();
            return supplier.Id;
        });

    /// <summary>在庫を管理する商品（商品×倉庫）の Id を返す（なければ作る）。</summary>
    /// <param name="code">商品コード。</param>
    /// <returns>商品の Id。</returns>
    protected Task<int> StockProductIdAsync(string code)
        => DbAsync(async db =>
        {
            if (await db.Products.Where(p => p.Code == code).Select(p => (int?)p.Id).FirstOrDefaultAsync() is { } id)
            {
                return id;
            }

            var product = new Product
            {
                Code = code, Name = $"在庫商品{code}", UnitId = await db.Units.Select(u => u.Id).FirstAsync(), UnitPrice = 100,
                InventoryControl = InventoryControl.ByWarehouse,
            };
            db.Products.Add(product);
            await db.SaveChangesAsync();
            return product.Id;
        });

    /// <summary>倉庫の Id を返す（なければ作る）。</summary>
    /// <param name="code">倉庫コード。</param>
    /// <returns>倉庫の Id。</returns>
    protected Task<int> WarehouseIdAsync(string code)
        => DbAsync(async db =>
        {
            if (await db.Warehouses.Where(w => w.Code == code).Select(w => (int?)w.Id).FirstOrDefaultAsync() is { } id)
            {
                return id;
            }

            var warehouse = new Warehouse { Code = code, Name = $"テスト倉庫{code}" };
            db.Warehouses.Add(warehouse);
            await db.SaveChangesAsync();
            return warehouse.Id;
        });

    /// <summary>振込の入金で使う自社の銀行口座の Id を返す（なければ作る）。</summary>
    /// <param name="depositType">預金の種別。</param>
    /// <returns>口座の Id。</returns>
    protected Task<int> BankAccountIdAsync(DepositType depositType = DepositType.Ordinary)
        => DbAsync(async db =>
        {
            var code = depositType == DepositType.Current ? "T-CUR" : "T-ORD";
            if (await db.BankAccounts.Where(a => a.Code == code).Select(a => (int?)a.Id).FirstOrDefaultAsync() is { } id)
            {
                return id;
            }

            var branch = await db.BankBranches.FirstOrDefaultAsync(b => b.BankCode == "9999" && b.BranchCode == "999");
            if (branch is null)
            {
                branch = new BankBranch { BankCode = "9999", BankName = "テスト銀行", BranchCode = "999", BranchName = "テスト支店" };
                db.BankBranches.Add(branch);
                await db.SaveChangesAsync();
            }

            var account = new BankAccount
            {
                Code = code, BankBranchId = branch.Id, DepositType = depositType,
                AccountNumber = depositType == DepositType.Current ? "2222222" : "1111111", HolderName = "テスト",
            };
            db.BankAccounts.Add(account);
            await db.SaveChangesAsync();
            return account.Id;
        });
}
