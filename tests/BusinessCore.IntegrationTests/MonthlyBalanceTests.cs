using System.Data.Common;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>月次残高が、仕訳の保存と同じトランザクションで、仕訳の集計どおりに更新されること。</summary>
public class MonthlyBalanceTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private static int _journalCounter;

    private static string NextNumber() => $"TJ{Interlocked.Increment(ref _journalCounter):D8}";

    /// <summary>テスト用の仕訳を作る（借方と貸方に1行ずつ）。</summary>
    private static JournalEntry Entry(DateOnly date, int debitAccount, int creditAccount, decimal amount, int? customerId)
        => JournalEntry.Create(
            JournalSourceType.Sales, NextNumber(), date, "月次残高テスト",
            [JournalLine.OfDebit(debitAccount, amount, customerId), JournalLine.OfCredit(creditAccount, amount)]);

    /// <summary>テスト用の得意先を登録して Id を返す（月次残高の補助に使う。実在する得意先にして、参照の確認 SQL にも通るようにする）。</summary>
    /// <param name="number">得意先を区別する番号（コードは T-MB と番号）。</param>
    private async Task<int> CustomerAsync(int number)
    {
        var customer = new Customer { Code = $"T-MB{number}", Name = $"月次残高テスト{number}" };
        await DbAsync(async db => { db.Add(customer); return await db.SaveChangesAsync(); });
        return customer.Id;
    }

    /// <summary>科目を2つ返す（シードの勘定科目）。</summary>
    private Task<(int A, int B)> AccountsAsync()
        => DbAsync(async db =>
        {
            var ids = await db.Accounts.OrderBy(a => a.Id).Select(a => a.Id).Take(2).ToListAsync();
            return (ids[0], ids[1]);
        });

    /// <summary>得意先の補助が指定の行を読む。</summary>
    private Task<List<MonthlyBalance>> RowsAsync(int customerId)
        => DbAsync(db => db.MonthlyBalances.AsNoTracking().Where(b => b.CustomerId == customerId).OrderBy(b => b.AccountId).ThenBy(b => b.MonthStart).ToListAsync());

    [Fact]
    public async Task 仕訳を保存すると月と科目と得意先ごとに集計され同じ月の仕訳は足される()
    {
        var (a, b) = await AccountsAsync();
        var customer01 = await CustomerAsync(1);
        await DbAsync(async db =>
        {
            db.JournalEntries.Add(Entry(new DateOnly(2031, 1, 5), a, b, 1000, customer01));
            db.JournalEntries.Add(Entry(new DateOnly(2031, 1, 31), a, b, 250, customer01));
            db.JournalEntries.Add(Entry(new DateOnly(2031, 2, 1), a, b, 70, customer01));
            await db.SaveChangesAsync();
            return 0;
        });

        var rows = (await RowsAsync(customer01)).Where(r => r.AccountId == a).ToList();
        Assert.Equal(2, rows.Count);
        Assert.Equal((new DateOnly(2031, 1, 1), 1250m, 0m), (rows[0].MonthStart, rows[0].Debit, rows[0].Credit));
        Assert.Equal((new DateOnly(2031, 2, 1), 70m, 0m), (rows[1].MonthStart, rows[1].Debit, rows[1].Credit));
        // 相手の科目（補助なし）は CustomerId = 0 の行にまとまる。
        var noCustomer = await DbAsync(db => db.MonthlyBalances.AsNoTracking().Where(m => m.AccountId == b && m.CustomerId == 0 && m.MonthStart == new DateOnly(2031, 1, 1)).SingleAsync());
        Assert.True(noCustomer.Credit >= 1250m);
        Assert.Empty(await Factory.MonthlyBalanceMismatchesAsync());
    }

    [Fact]
    public async Task 取消の赤仕訳が元と別の月でも月ごとに打ち消される()
    {
        var (a, b) = await AccountsAsync();
        var customer02 = await CustomerAsync(2);
        var original = Entry(new DateOnly(2031, 3, 31), a, b, 500, customer02);
        await DbAsync(async db => { db.JournalEntries.Add(original); await db.SaveChangesAsync(); return 0; });

        await DbAsync(async db =>
        {
            var loaded = await db.JournalEntries.Include(j => j.Lines).SingleAsync(j => j.EntryNumber == original.EntryNumber);
            db.JournalEntries.Add(loaded.Reverse(NextNumber(), new DateOnly(2031, 4, 2), "取消"));
            await db.SaveChangesAsync();
            return 0;
        });

        var rows = (await RowsAsync(customer02)).Where(r => r.AccountId == a).ToList();
        Assert.Equal((500m, -500m), (rows[0].Debit, rows[1].Debit));
        Assert.Equal(new DateOnly(2031, 4, 1), rows[1].MonthStart);
        Assert.Empty(await Factory.MonthlyBalanceMismatchesAsync());
    }

    [Fact]
    public async Task 赤仕訳だけの月にもマイナスの行ができる()
    {
        var (a, b) = await AccountsAsync();
        var customer03 = await CustomerAsync(3);
        await DbAsync(async db =>
        {
            db.JournalEntries.Add(Entry(new DateOnly(2031, 5, 10), a, b, -300, customer03));
            await db.SaveChangesAsync();
            return 0;
        });

        var row = Assert.Single(await RowsAsync(customer03), r => r.AccountId == a);
        Assert.Equal((-300m, 0m), (row.Debit, row.Credit));
        Assert.Empty(await Factory.MonthlyBalanceMismatchesAsync());
    }

    [Fact]
    public async Task 仕訳のない保存では月次残高を触らない()
    {
        var before = await DbAsync(db => db.MonthlyBalances.CountAsync());
        await DbAsync(async db =>
        {
            db.Customers.Add(new Customer { Code = "T-MB01", Name = "月次残高テスト" });
            await db.SaveChangesAsync();
            return 0;
        });

        Assert.Equal(before, await DbAsync(db => db.MonthlyBalances.CountAsync()));
    }

    [Fact]
    public async Task 既存の仕訳の変更と削除と明細の追加は例外になる()
    {
        var (a, b) = await AccountsAsync();
        var customer04 = await CustomerAsync(4);
        var entry = Entry(new DateOnly(2031, 6, 1), a, b, 100, customer04);
        await DbAsync(async db => { db.JournalEntries.Add(entry); await db.SaveChangesAsync(); return 0; });

        await DbAsync(async db =>
        {
            var loaded = await db.JournalEntries.Include(j => j.Lines).SingleAsync(j => j.EntryNumber == entry.EntryNumber);
            db.Entry(loaded).Property(j => j.Description).CurrentValue = "書き換え";
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            return 0;
        });
        await DbAsync(async db =>
        {
            var loaded = await db.JournalEntries.Include(j => j.Lines).SingleAsync(j => j.EntryNumber == entry.EntryNumber);
            db.JournalEntries.Remove(loaded);
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            return 0;
        });
        await DbAsync(async db =>
        {
            var loaded = await db.JournalEntries.Include(j => j.Lines).SingleAsync(j => j.EntryNumber == entry.EntryNumber);
            loaded.Lines.Add(JournalLine.OfDebit(a, 5, customer04));
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            return 0;
        });
        Assert.Empty(await Factory.MonthlyBalanceMismatchesAsync());
    }

    [Fact]
    public async Task 月次残高を直接変更すると例外になる()
    {
        var (a, b) = await AccountsAsync();
        var customer09 = await CustomerAsync(9);
        await DbAsync(async db => { db.JournalEntries.Add(Entry(new DateOnly(2031, 12, 1), a, b, 100, customer09)); await db.SaveChangesAsync(); return 0; });

        await DbAsync(async db =>
        {
            var row = await db.MonthlyBalances.FirstAsync(m => m.CustomerId == customer09);
            db.Entry(row).Property(r => r.Debit).CurrentValue = 1;
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            return 0;
        });
        await DbAsync(async db =>
        {
            db.Remove(await db.MonthlyBalances.FirstAsync(m => m.CustomerId == customer09));
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            return 0;
        });
        await DbAsync(async db =>
        {
            db.Add(new MonthlyBalance());
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            return 0;
        });
        Assert.Empty(await Factory.MonthlyBalanceMismatchesAsync());
    }

    [Fact]
    public async Task 端数が行ごとにあれば合計が整数でも保存できない()
    {
        var (a, b) = await AccountsAsync();
        var customer = await CustomerAsync(13);
        await DbAsync(async db =>
        {
            db.JournalEntries.Add(JournalEntry.Create(
                JournalSourceType.Sales, NextNumber(), new DateOnly(2032, 1, 2), "端数",
                [JournalLine.OfDebit(a, 10.5m, customer), JournalLine.OfDebit(a, 10.5m, customer), JournalLine.OfCredit(b, 21)]));
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            return 0;
        });
        Assert.Empty(await RowsAsync(customer));
    }

    [Fact]
    public async Task 円未満の端数のある仕訳は保存できない()
    {
        var (a, b) = await AccountsAsync();
        var customer10 = await CustomerAsync(10);
        await DbAsync(async db =>
        {
            db.JournalEntries.Add(Entry(new DateOnly(2032, 1, 1), a, b, 10.5m, customer10));
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            return 0;
        });
        Assert.Empty(await RowsAsync(customer10));
    }

    [Fact]
    public async Task 呼び出し側のトランザクションに参加し巻き戻せば月次残高も戻る()
    {
        var (a, b) = await AccountsAsync();
        var customer05 = await CustomerAsync(5);

        // 呼び出し側がトランザクションを開くときは、再試行の戦略の中で行う（EF の決まり）。
        await DbAsync(db => db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            db.JournalEntries.Add(Entry(new DateOnly(2031, 7, 1), a, b, 800, customer05));
            await db.SaveChangesAsync();
            Assert.Single(await db.MonthlyBalances.Where(m => m.CustomerId == customer05 && m.AccountId == a).ToListAsync());
            await transaction.RollbackAsync();
            return 0;
        }));
        Assert.Empty(await RowsAsync(customer05));

        await DbAsync(db => db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            db.JournalEntries.Add(Entry(new DateOnly(2031, 7, 1), a, b, 800, customer05));
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return 0;
        }));
        Assert.Single(await RowsAsync(customer05), r => r.AccountId == a);
        Assert.Empty(await Factory.MonthlyBalanceMismatchesAsync());
    }

    [Fact]
    public async Task 同じ得意先と月への同時の登録でも合計が合う()
    {
        var (a, b) = await AccountsAsync();
        var customer06 = await CustomerAsync(6);
        var tasks = Enumerable.Range(0, 12).Select(i => Task.Run(() => DbAsync(async db =>
        {
            db.JournalEntries.Add(Entry(new DateOnly(2031, 8, 1 + i), a, b, 100, customer06));
            await db.SaveChangesAsync();
            return 0;
        })));
        await Task.WhenAll(tasks);

        var row = Assert.Single(await RowsAsync(customer06), r => r.AccountId == a);
        Assert.Equal(1200m, row.Debit);
        Assert.Empty(await Factory.MonthlyBalanceMismatchesAsync());
    }

    [Theory]
    [InlineData("[JournalEntries]", 101)]
    [InlineData("[JournalLines]", 102)]
    [InlineData("MonthlyBalances]", 103)]
    public async Task 保存の途中で一過性の失敗があっても再試行で仕訳が1件だけ残り月次残高が合う(string failAt, int customerNumber)
    {
        var (a, b) = await AccountsAsync();
        var customer = await CustomerAsync(customerNumber);
        var fault = new FailOnceInterceptor(failAt);
        var entry = Entry(new DateOnly(2031, 9, 1), a, b, 900, customer);
        await using (var db = new BusinessCoreDbContext(RetryingOptions(fault)))
        {
            db.JournalEntries.Add(entry);
            await db.SaveChangesAsync();
        }

        Assert.True(fault.Failed, "失敗を起こせていない");
        await AssertSingleJournalAsync(entry, customer, a, 900);
    }

    [Fact]
    public async Task 同期版の保存でも再試行で仕訳が1件だけ残り月次残高が合う()
    {
        var (a, b) = await AccountsAsync();
        var c910104 = await CustomerAsync(104);
        var fault = new FailOnceInterceptor("MonthlyBalances]");
        var entry = Entry(new DateOnly(2031, 9, 1), a, b, 910, c910104);
        using (var db = new BusinessCoreDbContext(RetryingOptions(fault)))
        {
            db.JournalEntries.Add(entry);
            db.SaveChanges();
        }

        Assert.True(fault.Failed, "失敗を起こせていない");
        await AssertSingleJournalAsync(entry, c910104, a, 910);
    }

    [Fact]
    public async Task コミットが確定したあとの通信の失敗でも仕訳は二重にならず成功と判定される()
    {
        var (a, b) = await AccountsAsync();
        var c910105 = await CustomerAsync(105);
        var fault = new FailAfterCommitInterceptor();
        var entry = Entry(new DateOnly(2031, 9, 1), a, b, 920, c910105);
        await using (var db = new BusinessCoreDbContext(RetryingOptions(null, fault)))
        {
            db.JournalEntries.Add(entry);
            await db.SaveChangesAsync();
        }

        Assert.True(fault.Failed, "失敗を起こせていない");
        await AssertSingleJournalAsync(entry, c910105, a, 920);
    }

    [Fact]
    public async Task 同期版の保存でもコミットが確定したあとの失敗で仕訳は二重にならない()
    {
        var (a, b) = await AccountsAsync();
        var customer = await CustomerAsync(14);
        var fault = new FailAfterCommitInterceptor();
        var entry = Entry(new DateOnly(2031, 9, 1), a, b, 940, customer);
        using (var db = new BusinessCoreDbContext(RetryingOptions(null, fault)))
        {
            db.JournalEntries.Add(entry);
            db.SaveChanges();
        }

        Assert.True(fault.Failed, "失敗を起こせていない");
        await AssertSingleJournalAsync(entry, customer, a, 940);
    }

    [Fact]
    public async Task 複数の仕訳を1回で保存してコミット後に失敗しても二重にならない()
    {
        var (a, b) = await AccountsAsync();
        var customer = await CustomerAsync(15);
        var fault = new FailAfterCommitInterceptor();
        var entries = new[] { Entry(new DateOnly(2031, 9, 1), a, b, 100, customer), Entry(new DateOnly(2031, 9, 2), a, b, 200, customer), Entry(new DateOnly(2031, 10, 3), a, b, 300, customer) };
        await using (var db = new BusinessCoreDbContext(RetryingOptions(null, fault)))
        {
            db.JournalEntries.AddRange(entries);
            await db.SaveChangesAsync();
        }

        Assert.True(fault.Failed, "失敗を起こせていない");
        await DbAsync(async db =>
        {
            var numbers = entries.Select(e => e.EntryNumber).ToList();
            Assert.Equal(3, await db.JournalEntries.CountAsync(j => numbers.Contains(j.EntryNumber)));
            return 0;
        });
        var rows = (await RowsAsync(customer)).Where(r => r.AccountId == a).ToList();
        Assert.Equal([300m, 300m], rows.Select(r => r.Debit).ToList());
        Assert.Empty(await Factory.MonthlyBalanceMismatchesAsync());
    }

    [Fact]
    public async Task コミットの前の失敗でも再試行で仕訳が1件だけ残る()
    {
        var (a, b) = await AccountsAsync();
        var c910106 = await CustomerAsync(106);
        var fault = new FailBeforeCommitInterceptor();
        var entry = Entry(new DateOnly(2031, 9, 1), a, b, 930, c910106);
        await using (var db = new BusinessCoreDbContext(RetryingOptions(null, fault)))
        {
            db.JournalEntries.Add(entry);
            await db.SaveChangesAsync();
        }

        Assert.True(fault.Failed, "失敗を起こせていない");
        await AssertSingleJournalAsync(entry, c910106, a, 930);
    }

    [Theory]
    [InlineData("MonthlyBalances]", "T-MB31")]
    [InlineData("[JournalEntries]", "T-MB32")]
    [InlineData("commit-before", "T-MB33")]
    [InlineData("commit-after", "T-MB34")]
    public async Task 業務の保存の途中で一過性の失敗があっても参照と月次残高が壊れない(string failAt, string code)
    {
        // 現金の得意先の売上を赤伝で取り消す。赤伝・入金の取消・元伝票の更新・仕訳が1回の保存に入る。
        var customer = new Customer { Code = code, Name = $"月次残高{code}", ClosingDayValues = [20], SettlementType = SettlementType.Cash };
        await DbAsync(async db => { db.Add(customer); return await db.SaveChangesAsync(); });
        var productId = await DbAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());
        var categoryId = await DbAsync(db => db.LineCategories.Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == LineBehavior.Normal).Select(c => c.Id).FirstAsync());
        var slipId = await WithAsync(sp => sp.GetRequiredService<DirectSaleService>().CreateDirectAsync(new DirectSaleInput
        {
            CustomerId = customer.Id,
            SalesDate = new DateOnly(2079, 2, 10),
            Lines = [new() { LineCategoryId = categoryId, ProductId = productId, Quantity = 1, UnitPrice = 10_000 }],
        }));
        var rowVersion = Convert.ToBase64String(await DbAsync(db => db.SalesSlips.Where(s => s.Id == slipId).Select(s => s.RowVersion).SingleAsync()));

        // 起動（マイグレーション・シード）では失敗させず、取消の直前に有効にする。
        IFaultInterceptor fault = failAt switch
        {
            "commit-before" => new FailBeforeCommitInterceptor { Armed = false },
            "commit-after" => new FailAfterCommitInterceptor { Armed = false },
            _ => new FailOnceInterceptor(failAt) { Armed = false },
        };
        await using var faulty = Factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.ConfigureDbContext<BusinessCoreDbContext>(o => o.AddInterceptors(fault))));
        await using (var scope = faulty.Services.CreateAsyncScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<SalesSlipService>();
            fault.Armed = true;
            await service.ReverseAsync(slipId, new DateOnly(2079, 2, 12), rowVersion);
        }

        Assert.True(fault.Failed, "失敗を起こせていない");
        await DbAsync(async db =>
        {
            var slips = await db.SalesSlips.Where(s => s.CustomerId == customer.Id).ToListAsync();
            Assert.Equal(2, slips.Count);
            Assert.Single(slips, s => s.ReversalOfId == slipId);
            var receipts = await db.Receipts.Where(r => r.CustomerId == customer.Id).ToListAsync();
            Assert.Equal(2, receipts.Count);
            Assert.Single(receipts, r => r.ReversalOfId != null && receipts.Any(o => o.Id == r.ReversalOfId));
            return 0;
        });
        Assert.Empty(await Factory.BrokenReferencesAsync());
        Assert.Empty(await Factory.MonthlyBalanceMismatchesAsync());
    }

    [Fact]
    public async Task 本物のマイグレーションで既存の仕訳から作った月次残高が仕訳と一致する()
    {
        var connection = new SqlConnectionStringBuilder(Factory.ConnectionString) { InitialCatalog = $"BusinessCoreMig_{Guid.NewGuid():N}" }.ConnectionString;
        var options = new DbContextOptionsBuilder<BusinessCoreDbContext>()
            .UseSqlServer(connection)
            .ReplaceService<IMigrationsSqlGenerator, NoForeignKeyMigrationsSqlGenerator>()
            .Options;
        await using var db = new BusinessCoreDbContext(options);
        try
        {
            // 月次残高ができる前の状態まで移行し、仕訳（補助あり・なし、赤仕訳、月またぎ）を SQL で入れてから、最新まで移行する。
            await db.GetService<IMigrator>().MigrateAsync("20261222090330_FixedWidthDocumentNumbers");
            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO [JournalEntries] ([SourceType], [EntryNumber], [EntryDate], [Description], [CreatedAt], [CreatedBy])
                VALUES (1, 'MG00000001', '2031-01-31', 'a', SYSUTCDATETIME(), 't'), (1, 'MG00000002', '2031-02-01', 'b', SYSUTCDATETIME(), 't'), (1, 'MG00000003', '2031-02-02', 'c', SYSUTCDATETIME(), 't');
                INSERT INTO [JournalLines] ([JournalEntryId], [LineNo], [AccountId], [Debit], [Credit], [CustomerId])
                SELECT e.[Id], v.[LineNo], v.[AccountId], v.[Debit], v.[Credit], v.[CustomerId]
                FROM [JournalEntries] e
                JOIN (VALUES ('MG00000001', 1, 1, 1000, 0, 77), ('MG00000001', 2, 2, 0, 1000, NULL),
                             ('MG00000002', 1, 1, 200, 0, 77), ('MG00000002', 2, 2, 0, 200, NULL),
                             ('MG00000003', 1, 1, -50, 0, 77), ('MG00000003', 2, 2, 0, -50, NULL)) AS v ([Number], [LineNo], [AccountId], [Debit], [Credit], [CustomerId])
                    ON v.[Number] = e.[EntryNumber];
                """);
            await db.Database.MigrateAsync();

            var rows = await db.MonthlyBalances.AsNoTracking().OrderBy(m => m.AccountId).ThenBy(m => m.CustomerId).ThenBy(m => m.MonthStart).ToListAsync();
            Assert.Equal(
                [(1, 77, new DateOnly(2031, 1, 1), 1000m, 0m), (1, 77, new DateOnly(2031, 2, 1), 150m, 0m), (2, 0, new DateOnly(2031, 1, 1), 0m, 1000m), (2, 0, new DateOnly(2031, 2, 1), 0m, 150m)],
                rows.Select(r => (r.AccountId, r.CustomerId, r.MonthStart, r.Debit, r.Credit)).ToList());
            Assert.Empty(await Factory.MonthlyBalanceMismatchesAsync(connection));
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }

    [Fact]
    public async Task 照合の確認は食い違いを見つける()
    {
        var (a, b) = await AccountsAsync();
        var customer07 = await CustomerAsync(7);
        await DbAsync(async db =>
        {
            db.JournalEntries.Add(Entry(new DateOnly(2031, 10, 1), a, b, 100, customer07));
            await db.SaveChangesAsync();
            return 0;
        });
        Assert.Empty(await Factory.MonthlyBalanceMismatchesAsync());

        try
        {
            await DbAsync(db => db.Database.ExecuteSqlRawAsync("UPDATE [MonthlyBalances] SET [Debit] = [Debit] + 1 WHERE [CustomerId] = {1} AND [AccountId] = {0}", a, customer07));
            Assert.Single(await Factory.MonthlyBalanceMismatchesAsync());
        }
        finally
        {
            await DbAsync(db => db.Database.ExecuteSqlRawAsync("UPDATE [MonthlyBalances] SET [Debit] = [Debit] - 1 WHERE [CustomerId] = {1} AND [AccountId] = {0}", a, customer07));
        }

        Assert.Empty(await Factory.MonthlyBalanceMismatchesAsync());
    }

    [Fact]
    public async Task 照合の確認は行の欠落と余分な行も見つける()
    {
        var (a, b) = await AccountsAsync();
        var customer11 = await CustomerAsync(11);
        var customer12 = await CustomerAsync(12);
        await DbAsync(async db =>
        {
            db.JournalEntries.Add(Entry(new DateOnly(2032, 2, 1), a, b, 100, customer11));
            await db.SaveChangesAsync();
            return 0;
        });

        var saved = await DbAsync(db => db.MonthlyBalances.AsNoTracking().Where(m => m.CustomerId == customer11).Select(m => new { m.MonthStart, m.AccountId, m.Debit, m.Credit }).SingleAsync());
        try
        {
            // 月次残高の行がない（仕訳だけある）。
            await DbAsync(db => db.Database.ExecuteSqlRawAsync("DELETE FROM [MonthlyBalances] WHERE [CustomerId] = {0}", customer11));
            Assert.Single(await Factory.MonthlyBalanceMismatchesAsync());

            // 仕訳のない行がある。
            await DbAsync(db => db.Database.ExecuteSqlRawAsync(
                "INSERT INTO [MonthlyBalances] ([MonthStart], [AccountId], [CustomerId], [Debit], [Credit]) VALUES ({0}, {1}, {4}, {2}, {3}), ({0}, {1}, {5}, 1, 0)",
                saved.MonthStart, saved.AccountId, saved.Debit, saved.Credit, customer11, customer12));
            Assert.Single(await Factory.MonthlyBalanceMismatchesAsync());
        }
        finally
        {
            // 途中で失敗しても、後続のテストと後片付けの照合に影響しないよう、元の状態に戻す。
            await DbAsync(db => db.Database.ExecuteSqlRawAsync("DELETE FROM [MonthlyBalances] WHERE [CustomerId] IN ({0}, {1})", customer11, customer12));
            await DbAsync(db => db.Database.ExecuteSqlRawAsync(
                "INSERT INTO [MonthlyBalances] ([MonthStart], [AccountId], [CustomerId], [Debit], [Credit]) VALUES ({0}, {1}, {4}, {2}, {3})",
                saved.MonthStart, saved.AccountId, saved.Debit, saved.Credit, customer11));
        }

        Assert.Empty(await Factory.MonthlyBalanceMismatchesAsync());
    }

    [Fact]
    public async Task 移行のSQLで仕訳から作った月次残高は更新で作った値と一致する()
    {
        var (a, b) = await AccountsAsync();
        var customer08 = await CustomerAsync(8);
        await DbAsync(async db =>
        {
            db.JournalEntries.Add(Entry(new DateOnly(2031, 11, 15), a, b, 123, customer08));
            db.JournalEntries.Add(Entry(new DateOnly(2031, 11, 20), a, b, -23, null));
            await db.SaveChangesAsync();
            return 0;
        });
        var before = await DbAsync(db => db.MonthlyBalances.AsNoTracking().OrderBy(m => m.AccountId).ThenBy(m => m.CustomerId).ThenBy(m => m.MonthStart)
            .Select(m => new { m.AccountId, m.CustomerId, m.MonthStart, m.Debit, m.Credit }).ToListAsync());

        // 同じ文で作り直しても同じ行になる（他のテストと同じ DB だが、このテストは同じクラス内で順番に実行される）。
        await DbAsync(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlRawAsync("DELETE FROM [MonthlyBalances]");
            await db.Database.ExecuteSqlRawAsync(MonthlyBalanceMigration.BackfillSql);
            await transaction.CommitAsync();
            return 0;
        });
        var after = await DbAsync(db => db.MonthlyBalances.AsNoTracking().OrderBy(m => m.AccountId).ThenBy(m => m.CustomerId).ThenBy(m => m.MonthStart)
            .Select(m => new { m.AccountId, m.CustomerId, m.MonthStart, m.Debit, m.Credit }).ToListAsync());

        Assert.Equal(before, after);
        Assert.Empty(await Factory.MonthlyBalanceMismatchesAsync());
    }

    /// <summary>失敗を人工的に起こす（再試行の対象になるタイムアウト）ための、再試行つきの接続設定を作る。</summary>
    private DbContextOptions<BusinessCoreDbContext> RetryingOptions(params IInterceptor?[] interceptors)
        => new DbContextOptionsBuilder<BusinessCoreDbContext>()
            .UseSqlServer(Factory.ConnectionString, o => o.EnableRetryOnFailure(3, TimeSpan.FromMilliseconds(10), null))
            .AddInterceptors(interceptors.OfType<IInterceptor>())
            .Options;

    /// <summary>仕訳が1件だけ（明細2行つき）保存され、月次残高がその金額になっていることを確かめる。</summary>
    private async Task AssertSingleJournalAsync(JournalEntry entry, int customer, int account, decimal debit)
    {
        await DbAsync(async db =>
        {
            Assert.Equal(1, await db.JournalEntries.CountAsync(j => j.EntryNumber == entry.EntryNumber));
            Assert.Equal(2, await db.JournalEntries.Where(j => j.EntryNumber == entry.EntryNumber).SelectMany(j => j.Lines).CountAsync());
            return 0;
        });
        Assert.Equal(debit, Assert.Single(await RowsAsync(customer), r => r.AccountId == account).Debit);
        Assert.Empty(await Factory.MonthlyBalanceMismatchesAsync());
    }

    /// <summary>1回だけ失敗を起こすテスト用のインターセプターに共通の操作。</summary>
    private interface IFaultInterceptor : IInterceptor
    {
        /// <summary>失敗を起こす状態か（業務のテストは、準備の保存では失敗させない）。</summary>
        bool Armed { get; set; }

        /// <summary>失敗を起こしたか。</summary>
        bool Failed { get; }
    }

    /// <summary>指定の文字列を含む SQL の1回目の実行で、再試行の対象になる失敗（タイムアウト）を起こす。</summary>
    /// <param name="marker">失敗させる SQL に含まれる文字列。</param>
    private sealed class FailOnceInterceptor(string marker) : DbCommandInterceptor, IFaultInterceptor
    {
        /// <inheritdoc/>
        public bool Armed { get; set; } = true;

        /// <inheritdoc/>
        public bool Failed { get; private set; }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            MaybeFail(command);
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
        {
            MaybeFail(command);
            return base.NonQueryExecuting(command, eventData, result);
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            MaybeFail(command);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            MaybeFail(command);
            return base.ReaderExecuting(command, eventData, result);
        }

        /// <summary>読み取りの SELECT ではなく、書き込みの SQL か。</summary>
        private static bool IsWrite(string sql)
            => sql.Contains("INSERT", StringComparison.Ordinal) || sql.Contains("MERGE", StringComparison.Ordinal) || sql.Contains("UPDATE", StringComparison.Ordinal);

        private void MaybeFail(DbCommand command)
        {
            if (Armed && !Failed && command.CommandText.Contains(marker, StringComparison.Ordinal) && IsWrite(command.CommandText))
            {
                Failed = true;
                throw new TimeoutException("テスト用の一過性の失敗");
            }
        }
    }

    /// <summary>コミットが確定したあとで、1回だけ失敗を起こす（サーバーでは確定済みなのに、クライアントには失敗と見える状態）。</summary>
    private sealed class FailAfterCommitInterceptor : DbTransactionInterceptor, IFaultInterceptor
    {
        /// <inheritdoc/>
        public bool Armed { get; set; } = true;

        /// <inheritdoc/>
        public bool Failed { get; private set; }

        public override void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData)
        {
            if (Armed && !Failed)
            {
                Failed = true;
                throw new TimeoutException("テスト用の一過性の失敗（コミット後）");
            }

            base.TransactionCommitted(transaction, eventData);
        }

        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            if (Armed && !Failed)
            {
                Failed = true;
                throw new TimeoutException("テスト用の一過性の失敗（コミット後）");
            }

            return base.TransactionCommittedAsync(transaction, eventData, cancellationToken);
        }
    }

    /// <summary>コミットの直前に、1回だけ失敗を起こす。</summary>
    private sealed class FailBeforeCommitInterceptor : DbTransactionInterceptor, IFaultInterceptor
    {
        /// <inheritdoc/>
        public bool Armed { get; set; } = true;

        /// <inheritdoc/>
        public bool Failed { get; private set; }

        public override InterceptionResult TransactionCommitting(DbTransaction transaction, TransactionEventData eventData, InterceptionResult result)
        {
            if (Armed && !Failed)
            {
                Failed = true;
                throw new TimeoutException("テスト用の一過性の失敗（コミット前）");
            }

            return base.TransactionCommitting(transaction, eventData, result);
        }

        public override ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (Armed && !Failed)
            {
                Failed = true;
                throw new TimeoutException("テスト用の一過性の失敗（コミット前）");
            }

            return base.TransactionCommittingAsync(transaction, eventData, result, cancellationToken);
        }
    }
}
