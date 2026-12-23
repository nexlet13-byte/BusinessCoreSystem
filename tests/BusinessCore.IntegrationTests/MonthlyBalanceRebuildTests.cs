using System.Net;
using BusinessCore.Application.Accounting;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>残高再計算（月次残高と仕訳の照合、作り直し、保存との待ち合わせ、管理者だけが使える画面）。</summary>
public class MonthlyBalanceRebuildTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private static int _journalCounter;

    private static int _customerCounter;

    /// <summary>仕訳の番号を作る。</summary>
    private static string NextNumber() => $"TB{Interlocked.Increment(ref _journalCounter):D8}";

    /// <summary>テスト用の仕訳（借方に得意先つき、貸方は補助なし）。</summary>
    private static JournalEntry Entry(DateOnly date, int debitAccount, int creditAccount, decimal amount, int customerId)
        => JournalEntry.Create(
            JournalSourceType.Sales, NextNumber(), date, "残高再計算のテスト",
            [JournalLine.OfDebit(debitAccount, amount, customerId), JournalLine.OfCredit(creditAccount, amount)]);

    /// <summary>得意先と、仕訳に使う科目 2 つを用意し、月をまたぐ仕訳を登録する。</summary>
    /// <returns>得意先の Id と、借方・貸方の科目の Id。</returns>
    private async Task<(int Customer, int A, int B)> SeedAsync()
    {
        var n = Interlocked.Increment(ref _customerCounter);
        var customer = new Customer { Code = $"T-RB{n}", Name = $"残高再計算テスト{n}" };
        return await DbAsync(async db =>
        {
            db.Add(customer);
            await db.SaveChangesAsync();
            var ids = await db.Accounts.OrderBy(a => a.Id).Select(a => a.Id).Take(2).ToListAsync();
            db.JournalEntries.Add(Entry(new DateOnly(2033, 1, 10), ids[0], ids[1], 1_000, customer.Id));
            db.JournalEntries.Add(Entry(new DateOnly(2033, 2, 10), ids[0], ids[1], 250, customer.Id));
            db.JournalEntries.Add(Entry(new DateOnly(2033, 3, 10), ids[0], ids[1], 70, customer.Id));
            await db.SaveChangesAsync();
            return (customer.Id, ids[0], ids[1]);
        });
    }

    /// <summary>SQL で月次残高を直接変える（EF を通らない変更を再現する）。</summary>
    /// <param name="sql">実行する SQL。</param>
    private async Task SqlAsync(string sql) => await DbAsync(async db => await db.Database.ExecuteSqlRawAsync(sql));

    /// <summary>月次残高を、値の違い・行の欠け・余分な行の3種類でずらす。</summary>
    /// <param name="seed">用意したデータ。</param>
    private async Task CorruptAsync((int Customer, int A, int B) seed)
    {
        await SqlAsync($"UPDATE [MonthlyBalances] SET [Debit] = [Debit] + 1 WHERE [AccountId] = {seed.A} AND [CustomerId] = {seed.Customer} AND [MonthStart] = '2033-01-01'");
        await SqlAsync($"DELETE FROM [MonthlyBalances] WHERE [AccountId] = {seed.A} AND [CustomerId] = {seed.Customer} AND [MonthStart] = '2033-02-01'");
        await SqlAsync($"INSERT INTO [MonthlyBalances] ([MonthStart], [AccountId], [CustomerId], [Debit], [Credit]) VALUES ('2090-01-01', {seed.A}, 0, 5, 0)");
    }

    private Task<MonthlyBalanceCheck> CheckAsync() => WithAsync(sp => sp.GetRequiredService<IMonthlyBalanceMaintenance>().CheckAsync());

    private Task<MonthlyBalanceRebuildResult> RebuildAsync() => WithAsync(sp => sp.GetRequiredService<IMonthlyBalanceMaintenance>().RebuildAsync());

    /// <summary>別の接続で、トランザクションの中でアプリケーションロックを取って返す（コミットか巻き戻すまで持ち続ける）。</summary>
    /// <param name="mode">Shared か Exclusive。</param>
    private async Task<SqlTransaction> HoldLockAsync(string mode)
    {
        var connection = new SqlConnection(Factory.ConnectionString);
        await connection.OpenAsync();
        var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"DECLARE @r int; EXEC @r = sp_getapplock 'MonthlyBalances', '{mode}', 'Transaction', 0; IF @r < 0 THROW 50000, 'lock failed', 1;";
        await command.ExecuteNonQueryAsync();
        return transaction;
    }

    [Fact]
    public async Task 照合は値の違いと行の欠けと余分な行を一覧にし何も変えない()
    {
        var seed = await SeedAsync();
        Assert.Equal(0, (await CheckAsync()).MismatchCount);

        await CorruptAsync(seed);
        var check = await CheckAsync();
        Assert.Equal(3, check.MismatchCount);
        var changed = Assert.Single(check.Mismatches, m => m is { MissingInMonthly: false, MissingInJournals: false });
        Assert.Equal((new DateOnly(2033, 1, 1), 1_001m, 1_000m), (changed.MonthStart, changed.MonthlyDebit, changed.JournalDebit));
        Assert.Equal(new DateOnly(2033, 2, 1), Assert.Single(check.Mismatches, m => m.MissingInMonthly).MonthStart);
        var extra = Assert.Single(check.Mismatches, m => m.MissingInJournals);
        Assert.Equal((new DateOnly(2090, 1, 1), 5m, null), (extra.MonthStart, extra.MonthlyDebit, extra.JournalDebit));
        Assert.Null(extra.CustomerCode);
        Assert.NotEmpty(extra.AccountName);
        Assert.Equal(3, (await Factory.MonthlyBalanceMismatchesAsync()).Count);

        // 照合は何も変えない（もう一度やっても同じ）。
        Assert.Equal(3, (await CheckAsync()).MismatchCount);
        await RebuildAsync();
    }

    [Fact]
    public async Task 作り直すと月次残高が仕訳の集計と一致し仕訳は変わらない()
    {
        var seed = await SeedAsync();
        await CorruptAsync(seed);
        var journalsBefore = await DbAsync(db => db.JournalEntries.CountAsync());
        var rowsWithMismatch = (await CheckAsync()).MonthlyRows;

        var result = await RebuildAsync();

        Assert.Equal(rowsWithMismatch, result.RowsBefore);
        Assert.Equal(3, result.Fixed);
        var check = await CheckAsync();
        Assert.Equal(0, check.MismatchCount);
        Assert.Equal(check.JournalRows, check.MonthlyRows);
        Assert.Equal(result.RowsAfter, check.MonthlyRows);
        Assert.Empty(await Factory.MonthlyBalanceMismatchesAsync());
        Assert.Equal(journalsBefore, await DbAsync(db => db.JournalEntries.CountAsync()));
    }

    [Fact]
    public async Task 作り直しの間は仕訳の保存が待たされ待ちきれなければ再計算中のエラーになり何も残らない()
    {
        var seed = await SeedAsync();
        var entry = Entry(new DateOnly(2033, 4, 1), seed.A, seed.B, 99, seed.Customer);
        var original = MonthlyBalanceLock.TimeoutMilliseconds;
        MonthlyBalanceLock.TimeoutMilliseconds = 500;
        try
        {
            await using var rebuilding = await HoldLockAsync("Exclusive");
            var ex = await Assert.ThrowsAsync<DomainException>(() => DbAsync(async db =>
            {
                db.JournalEntries.Add(entry);
                return await db.SaveChangesAsync();
            }));
            Assert.Contains("再計算中", ex.Message, StringComparison.Ordinal);
            await rebuilding.RollbackAsync();
        }
        finally
        {
            MonthlyBalanceLock.TimeoutMilliseconds = original;
        }

        Assert.False(await DbAsync(db => db.JournalEntries.AnyAsync(j => j.EntryNumber == entry.EntryNumber)));
        Assert.Empty(await Factory.MonthlyBalanceMismatchesAsync());

        // 再計算が終われば、同じ保存が通る。
        await DbAsync(async db =>
        {
            db.JournalEntries.Add(Entry(new DateOnly(2033, 4, 1), seed.A, seed.B, 99, seed.Customer));
            return await db.SaveChangesAsync();
        });
        Assert.Empty(await Factory.MonthlyBalanceMismatchesAsync());
    }

    [Fact]
    public async Task 仕訳を保存している処理が終わらないときは作り直せずエラーになり月次残高は変わらない()
    {
        var seed = await SeedAsync();
        await CorruptAsync(seed);
        var original = MonthlyBalanceLock.TimeoutMilliseconds;
        MonthlyBalanceLock.TimeoutMilliseconds = 500;
        try
        {
            await using var saving = await HoldLockAsync("Shared");
            var ex = await Assert.ThrowsAsync<DomainException>(RebuildAsync);
            Assert.Contains("作り直せません", ex.Message, StringComparison.Ordinal);
            await saving.RollbackAsync();
        }
        finally
        {
            MonthlyBalanceLock.TimeoutMilliseconds = original;
        }

        // 作り直しは何もせず終わった（ずれたまま）。保存が終われば作り直せる。
        Assert.Equal(3, (await CheckAsync()).MismatchCount);
        await RebuildAsync();
        Assert.Empty(await Factory.MonthlyBalanceMismatchesAsync());
    }

    [Fact]
    public async Task 作り直しと仕訳の保存が同時に走っても月次残高は仕訳の集計と一致する()
    {
        var seed = await SeedAsync();
        var numbers = Enumerable.Range(0, 20).Select(_ => NextNumber()).ToList();
        using var cts = new CancellationTokenSource();
        var rebuilds = Task.Run(async () =>
        {
            var count = 0;
            while (!cts.IsCancellationRequested)
            {
                await RebuildAsync();
                count++;
            }

            return count;
        });

        // 作り直しの最中に、月をまたいで保存し続ける。保存は作り直しを待つだけで、失敗しない（待ち時間は20秒）。
        await Task.WhenAll(numbers.Select((number, i) => Task.Run(() => DbAsync(async db =>
        {
            db.JournalEntries.Add(JournalEntry.Create(
                JournalSourceType.Sales, number, new DateOnly(2033, 5 + (i % 3), 1 + i), "同時の保存",
                [JournalLine.OfDebit(seed.A, 10 + i, seed.Customer), JournalLine.OfCredit(seed.B, 10 + i)]));
            return await db.SaveChangesAsync();
        }))));
        await cts.CancelAsync();
        Assert.True(await rebuilds > 0);

        Assert.Equal(20, await DbAsync(db => db.JournalEntries.CountAsync(j => numbers.Contains(j.EntryNumber))));
        await RebuildAsync();
        Assert.Empty(await Factory.MonthlyBalanceMismatchesAsync());
    }

    [Fact]
    public async Task 画面は管理者だけが開け照合の結果を表示し作り直せる()
    {
        var seed = await SeedAsync();
        var admin = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await admin.DemoLoginAsync("admin@demo.local");
        var (clean, _) = await admin.GetFormAsync("/MonthlyBalanceRebuild");
        Assert.Contains("一致しています", clean, StringComparison.Ordinal);

        await CorruptAsync(seed);
        var (html, token) = await admin.GetFormAsync("/MonthlyBalanceRebuild");
        Assert.Contains("金額が違う", html, StringComparison.Ordinal);
        Assert.Contains("月次残高にない", html, StringComparison.Ordinal);
        Assert.Contains("仕訳にない", html, StringComparison.Ordinal);

        var posted = await admin.PostFormAsync("/MonthlyBalanceRebuild/Rebuild", token, new Dictionary<string, string>());
        Assert.Equal(HttpStatusCode.Redirect, posted.StatusCode);
        var (after, _) = await admin.GetFormAsync("/MonthlyBalanceRebuild");
        Assert.Contains("月次残高を作り直しました", after, StringComparison.Ordinal);
        Assert.Contains("一致しています", after, StringComparison.Ordinal);
        Assert.Empty(await Factory.MonthlyBalanceMismatchesAsync());
    }

    [Theory]
    [InlineData("sales@demo.local")]
    [InlineData("accounting@demo.local")]
    public async Task 管理者でないユーザーは画面を開けず作り直せない(string userName)
    {
        var seed = await SeedAsync();
        await CorruptAsync(seed);
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync(userName);
        var (_, token) = await client.GetFormAsync("/");

        var get = await client.GetAsync(new Uri("/MonthlyBalanceRebuild", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Redirect, get.StatusCode);
        Assert.Contains("AccessDenied", get.Headers.Location!.ToString(), StringComparison.Ordinal);
        var post = await client.PostFormAsync("/MonthlyBalanceRebuild/Rebuild", token, new Dictionary<string, string>());
        Assert.Equal(HttpStatusCode.Redirect, post.StatusCode);
        Assert.Contains("AccessDenied", post.Headers.Location!.ToString(), StringComparison.Ordinal);

        // 作り直されていない。
        Assert.Equal(3, (await CheckAsync()).MismatchCount);
        await RebuildAsync();
    }

    [Fact]
    public async Task 未ログインはログイン画面へ戻される()
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var response = await client.GetAsync(new Uri("/MonthlyBalanceRebuild", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("Login", response.Headers.Location!.ToString(), StringComparison.Ordinal);
    }
}
