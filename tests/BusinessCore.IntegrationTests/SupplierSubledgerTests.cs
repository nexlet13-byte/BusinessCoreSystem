using BusinessCore.Application.Accounting;
using BusinessCore.Application.Billing;
using BusinessCore.Domain.Accounting;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>補助の仕入先（仕訳明細の SupplierId と月次残高の SupplierId）の保存・制約・照合・作り直し。</summary>
public class SupplierSubledgerTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private static int _journalCounter;

    /// <summary>仕訳の番号を作る。</summary>
    private static string NextNumber() => $"TS{Interlocked.Increment(ref _journalCounter):D8}";

    /// <summary>テスト用の仕訳（借方に仕入先つき、貸方は補助なし）。</summary>
    private static JournalEntry Entry(DateOnly date, int debitAccount, int creditAccount, decimal amount, int? supplierId, int? customerId = null)
        => JournalEntry.Create(
            JournalSourceType.Sales, NextNumber(), date, "仕入先の補助のテスト",
            [JournalLine.OfDebit(debitAccount, amount, customerId, supplierId), JournalLine.OfCredit(creditAccount, amount)]);

    /// <summary>科目を2つ返す（シードの勘定科目）。</summary>
    private Task<(int A, int B)> AccountsAsync()
        => DbAsync(async db =>
        {
            var ids = await db.Accounts.OrderBy(a => a.Id).Select(a => a.Id).Take(2).ToListAsync();
            return (ids[0], ids[1]);
        });

    /// <summary>仕入先の補助が指定の行を読む。</summary>
    /// <param name="supplierId">仕入先の Id。</param>
    private Task<List<MonthlyBalance>> RowsAsync(int supplierId)
        => DbAsync(db => db.MonthlyBalances.AsNoTracking().Where(b => b.SupplierId == supplierId).OrderBy(b => b.AccountId).ThenBy(b => b.MonthStart).ToListAsync());

    /// <summary>SQL を実行する（EF を通らない変更を再現する）。</summary>
    /// <param name="sql">実行する SQL。</param>
    private async Task SqlAsync(string sql) => await DbAsync(async db => await db.Database.ExecuteSqlRawAsync(sql));

    [Fact]
    public async Task 仕入先の補助つきの仕訳は仕入先ごとに集計され取消の赤仕訳で打ち消される()
    {
        var (a, b) = await AccountsAsync();
        var original = Entry(new DateOnly(2034, 1, 5), a, b, 1_000, 7001);
        await DbAsync(async db =>
        {
            db.JournalEntries.Add(original);
            db.JournalEntries.Add(Entry(new DateOnly(2034, 1, 20), a, b, 250, 7001));
            db.JournalEntries.Add(Entry(new DateOnly(2034, 1, 21), a, b, 70, 7002));
            await db.SaveChangesAsync();
            return 0;
        });

        var first = Assert.Single(await RowsAsync(7001));
        Assert.Equal((a, 0, new DateOnly(2034, 1, 1), 1_250m), (first.AccountId, first.CustomerId, first.MonthStart, first.Debit));
        Assert.Equal(70m, Assert.Single(await RowsAsync(7002)).Debit);

        await DbAsync(async db =>
        {
            var loaded = await db.JournalEntries.Include(j => j.Lines).SingleAsync(j => j.EntryNumber == original.EntryNumber);
            Assert.Equal(7001, loaded.Lines.Single(l => l.Debit != 0).SupplierId);
            var red = loaded.Reverse(NextNumber(), new DateOnly(2034, 2, 3), "取消");
            Assert.Equal(7001, red.Lines.Single(l => l.Debit != 0).SupplierId);
            db.JournalEntries.Add(red);
            await db.SaveChangesAsync();
            return 0;
        });
        var rows = await RowsAsync(7001);
        Assert.Equal([1_250m, -1_000m], rows.OrderBy(r => r.MonthStart).Select(r => r.Debit));
        Assert.Empty(await Factory.MonthlyBalanceMismatchesAsync());
    }

    [Fact]
    public async Task 補助なしの行と得意先の行と仕入先の行は別の行として集計される()
    {
        var (a, b) = await AccountsAsync();
        await DbAsync(async db =>
        {
            var customer = new BusinessCore.Domain.Masters.Customer { Code = "T-SS2", Name = "補助の分離テスト" };
            db.Add(customer);
            await db.SaveChangesAsync();
            db.JournalEntries.Add(Entry(new DateOnly(2034, 3, 1), a, b, 10, null));
            db.JournalEntries.Add(Entry(new DateOnly(2034, 3, 2), a, b, 20, 7003));
            db.JournalEntries.Add(Entry(new DateOnly(2034, 3, 3), a, b, 5, null, customer.Id));
            await db.SaveChangesAsync();
            return 0;
        });
        var march = await DbAsync(db => db.MonthlyBalances.AsNoTracking().Where(m => m.AccountId == a && m.MonthStart == new DateOnly(2034, 3, 1)).ToListAsync());
        Assert.Equal(3, march.Count);
        Assert.Equal(10m, march.Single(m => m is { SupplierId: 0, CustomerId: 0 }).Debit);
        Assert.Equal(5m, march.Single(m => m.CustomerId != 0).Debit);
        Assert.Equal(20m, march.Single(m => m.SupplierId == 7003).Debit);
        Assert.Empty(await Factory.MonthlyBalanceMismatchesAsync());
    }

    [Fact]
    public async Task 得意先と仕入先を同時に持つ行と仕入先0の行は保存できず何も残らない()
    {
        var (a, b) = await AccountsAsync();
        var customerId = await DbAsync(async db =>
        {
            var customer = new BusinessCore.Domain.Masters.Customer { Code = "T-SS1", Name = "仕入先の補助テスト" };
            db.Add(customer);
            await db.SaveChangesAsync();
            return customer.Id;
        });

        var both = await Assert.ThrowsAnyAsync<DbUpdateException>(() => DbAsync(async db =>
        {
            db.JournalEntries.Add(Entry(new DateOnly(2034, 4, 1), a, b, 10, 7004, customerId));
            return await db.SaveChangesAsync();
        }));
        Assert.Contains("CK_JournalLines_OneSubledger", both.InnerException?.Message, StringComparison.Ordinal);

        var zero = await Assert.ThrowsAnyAsync<DbUpdateException>(() => DbAsync(async db =>
        {
            db.JournalEntries.Add(Entry(new DateOnly(2034, 4, 1), a, b, 10, 0));
            return await db.SaveChangesAsync();
        }));
        Assert.Contains("CK_JournalLines_SupplierId", zero.InnerException?.Message, StringComparison.Ordinal);

        Assert.Empty(await RowsAsync(7004));
        Assert.Empty(await Factory.MonthlyBalanceMismatchesAsync());
    }

    [Fact]
    public async Task 売掛金の残高と合計は仕入先つきの行があっても仕訳から直接求めた値と同じになる()
    {
        var (receivable, sales) = await DbAsync(async db =>
        {
            var ids = await db.Accounts.Where(x => x.Code == SystemAccountCodes.AccountsReceivable || x.Code == SystemAccountCodes.Sales)
                .OrderBy(x => x.Code).Select(x => x.Id).ToListAsync();
            return (ids[0], ids[1]);
        });
        var customerId = await DbAsync(async db =>
        {
            var customer = new BusinessCore.Domain.Masters.Customer { Code = "T-SS3", Name = "読み取りの影響テスト" };
            db.Add(customer);
            await db.SaveChangesAsync();
            db.JournalEntries.Add(Entry(new DateOnly(2035, 1, 10), receivable, sales, 100, null, customer.Id));
            db.JournalEntries.Add(Entry(new DateOnly(2035, 1, 11), receivable, sales, 40, 7007));
            await db.SaveChangesAsync();
            return customer.Id;
        });

        await DbAsync(async db =>
        {
            // 得意先の売掛金は、仕入先つきの行（得意先 0）を含まない。
            Assert.Equal(100m, await ReceivableLedger.Total(db).Where(l => l.CustomerId == customerId).SumAsync(l => l.Amount));
            var direct = await db.JournalEntries.SelectMany(j => j.Lines).Where(l => l.AccountId == receivable && l.CustomerId != null).SumAsync(l => l.Debit - l.Credit);
            Assert.Equal(direct, await ReceivableLedger.Total(db).SumAsync(l => l.Amount));

            // 補助を問わない合計（試算表など）は、仕入先つきの行も含めて、仕訳の合計と一致する。
            var sums = await BalanceSums.SumAsync(db, new DateOnly(2035, 1, 1), new DateOnly(2035, 2, 1), null, receivable, CancellationToken.None);
            Assert.Equal(140m, Assert.Single(sums).Debit);
            return 0;
        });
    }

    [Fact]
    public async Task 月次残高に得意先と仕入先を同時に持つ行は入れられない()
    {
        var (a, _) = await AccountsAsync();
        var ex = await Assert.ThrowsAsync<SqlException>(() => DbAsync(async db =>
            await db.Database.ExecuteSqlAsync($"INSERT INTO [MonthlyBalances] ([MonthStart], [AccountId], [CustomerId], [SupplierId], [Debit], [Credit]) VALUES ('2034-05-01', {a}, 1, 7005, 1, 0)")));
        Assert.Contains("CK_MonthlyBalances_OneSubledger", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 照合は仕入先の行のずれを見つけ作り直すと直る()
    {
        var (a, b) = await AccountsAsync();
        await DbAsync(async db =>
        {
            db.JournalEntries.Add(Entry(new DateOnly(2034, 6, 1), a, b, 100, 7006));
            db.JournalEntries.Add(Entry(new DateOnly(2034, 7, 1), a, b, 30, 7006));
            await db.SaveChangesAsync();
            return 0;
        });
        await SqlAsync($"UPDATE [MonthlyBalances] SET [Debit] = [Debit] + 1 WHERE [AccountId] = {a} AND [SupplierId] = 7006 AND [MonthStart] = '2034-06-01'");
        await SqlAsync($"DELETE FROM [MonthlyBalances] WHERE [AccountId] = {a} AND [SupplierId] = 7006 AND [MonthStart] = '2034-07-01'");
        await SqlAsync($"INSERT INTO [MonthlyBalances] ([MonthStart], [AccountId], [CustomerId], [SupplierId], [Debit], [Credit]) VALUES ('2034-08-01', {a}, 0, 7006, 5, 0)");

        var check = await WithAsync(sp => sp.GetRequiredService<IMonthlyBalanceMaintenance>().CheckAsync());
        var mine = check.Mismatches.Where(m => m.CustomerCode == "(仕入先 7006)").ToList();
        Assert.Equal(3, mine.Count);
        Assert.Equal(3, (await Factory.MonthlyBalanceMismatchesAsync()).Count);

        await WithAsync(sp => sp.GetRequiredService<IMonthlyBalanceMaintenance>().RebuildAsync());
        Assert.Empty(await Factory.MonthlyBalanceMismatchesAsync());
        Assert.Equal([100m, 30m], (await RowsAsync(7006)).OrderBy(r => r.MonthStart).Select(r => r.Debit));
    }
}
