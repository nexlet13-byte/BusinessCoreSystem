using BusinessCore.Application.Accounting;
using BusinessCore.Application.Billing;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Masters;
using BusinessCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>
/// 月次残高を使った読み取り（売掛金の残高・前期繰越、試算表・元帳の繰越、貸倒引当金の残高）が、
/// 仕訳から直接求めた値と同じになること。日付は月初・月の途中・月末・翌月初と、うるう日をまたぐ。
/// </summary>
public class MonthlyBalanceReadTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private static int _journalCounter;

    private static int _seedCounter;

    private static string NextNumber() => $"TR{Interlocked.Increment(ref _journalCounter):D8}";

    /// <summary>確かめる日付（月初、月の途中、月末、翌月初、うるう日の前後）。</summary>
    private static readonly DateOnly[] Days =
    [
        new(2031, 12, 31), new(2032, 1, 1), new(2032, 1, 2), new(2032, 1, 31), new(2032, 2, 1), new(2032, 2, 15),
        new(2032, 2, 28), new(2032, 2, 29), new(2032, 3, 1), new(2032, 3, 15), new(2032, 3, 31), new(2032, 4, 1), new(2032, 6, 30),
    ];

    /// <summary>テスト用の仕訳（借方と貸方に1行ずつ）。</summary>
    private static JournalEntry Entry(DateOnly date, int debitAccount, int creditAccount, decimal amount, int? debitCustomerId, int? creditCustomerId = null)
        => JournalEntry.Create(
            JournalSourceType.Sales, NextNumber(), date, "月次残高の読み取りテスト",
            [JournalLine.OfDebit(debitAccount, amount, debitCustomerId), JournalLine.OfCredit(creditAccount, amount, creditCustomerId)]);

    /// <summary>用意したデータの Id。</summary>
    /// <param name="C1">取引が多い得意先。</param>
    /// <param name="C2">取引が少ない得意先。</param>
    /// <param name="C3">残高が月をまたいで 0 に戻る得意先。</param>
    /// <param name="C4">仕訳のない得意先。</param>
    /// <param name="Receivable">売掛金の科目。</param>
    /// <param name="Allowance">貸倒引当金の科目。</param>
    /// <param name="Revenue">売上の科目（損益科目）。</param>
    private sealed record Seed(int C1, int C2, int C3, int C4, int Receivable, int Allowance, int Revenue);

    /// <summary>得意先を4社と、科目の Id を用意し、月・年度をまたぐ仕訳（赤仕訳・貸方・補助なし・損益科目を含む）を登録する。</summary>
    /// <returns>用意したデータの Id。</returns>
    private async Task<Seed> SeedAsync()
    {
        // 同じデータベースで何度も呼ばれるので、得意先のコードは毎回変える。
        var n = Interlocked.Increment(ref _seedCounter);
        var customers = Enumerable.Range(1, 4).Select(i => new Customer { Code = $"T-MR{n}-{i}", Name = $"読み取りテスト{n}-{i}" }).ToList();
        return await DbAsync(async db =>
        {
            db.AddRange(customers);
            await db.SaveChangesAsync();
            var (c1, c2, c3, c4) = (customers[0].Id, customers[1].Id, customers[2].Id, customers[3].Id);
            var ids = await db.Accounts.Where(a => a.Code == SystemAccountCodes.AccountsReceivable
                || a.Code == SystemAccountCodes.AllowanceForDoubtfulAccounts || a.Code == SystemAccountCodes.Cash || a.Category == AccountCategory.Revenue)
                .OrderBy(a => a.Id).ToListAsync();
            var receivable = ids.Single(a => a.Code == SystemAccountCodes.AccountsReceivable).Id;
            var allowance = ids.Single(a => a.Code == SystemAccountCodes.AllowanceForDoubtfulAccounts).Id;
            var cash = ids.Single(a => a.Code == SystemAccountCodes.Cash).Id;
            var revenue = ids.First(a => a.Category == AccountCategory.Revenue).Id;
            db.JournalEntries.AddRange(
                Entry(new DateOnly(2031, 12, 31), receivable, cash, 1_000, c1),
                Entry(new DateOnly(2032, 1, 1), receivable, cash, 200, c1),
                Entry(new DateOnly(2032, 1, 31), cash, receivable, 50, null, c1),
                Entry(new DateOnly(2032, 2, 1), receivable, cash, 3_000, c2),
                Entry(new DateOnly(2032, 2, 15), receivable, cash, -70, c1),
                Entry(new DateOnly(2032, 2, 29), receivable, cash, 400, c1),
                Entry(new DateOnly(2032, 3, 1), cash, receivable, 600, null, c2),
                Entry(new DateOnly(2032, 3, 15), receivable, cash, 5, c2),
                Entry(new DateOnly(2032, 3, 31), receivable, cash, 9_000, c1),
                Entry(new DateOnly(2032, 4, 1), receivable, cash, 7, c1),
                Entry(new DateOnly(2032, 1, 10), receivable, cash, 100, c3),
                Entry(new DateOnly(2032, 3, 5), cash, receivable, 100, null, c3),
                Entry(new DateOnly(2032, 1, 20), cash, allowance, 800, null),
                Entry(new DateOnly(2032, 2, 29), allowance, cash, 100, null),
                Entry(new DateOnly(2032, 3, 10), cash, allowance, 30, null),
                Entry(new DateOnly(2032, 3, 20), cash, revenue, 700, null),
                Entry(new DateOnly(2032, 4, 10), cash, revenue, 300, null),
                Entry(new DateOnly(2032, 4, 20), cash, revenue, 50, null));
            await db.SaveChangesAsync();
            return new Seed(c1, c2, c3, c4, receivable, allowance, revenue);
        });
    }

    /// <summary>仕訳だけから、売掛金の得意先ごとの残高（借方 − 貸方）を求める。月次残高を使わない基準の値。</summary>
    /// <param name="db">データベース。</param>
    /// <param name="receivable">売掛金の科目の Id。</param>
    /// <param name="through">この日以前。null なら全期間。</param>
    private static async Task<Dictionary<int, decimal>> ReceivableFromJournalsAsync(BusinessCoreDbContext db, int receivable, DateOnly? through)
    {
        var lines = await db.JournalEntries.Where(j => through == null || j.EntryDate <= through)
            .SelectMany(j => j.Lines).Where(l => l.AccountId == receivable && l.CustomerId != null)
            .Select(l => new { CustomerId = l.CustomerId!.Value, l.Debit, l.Credit }).ToListAsync();
        return lines.GroupBy(l => l.CustomerId).ToDictionary(g => g.Key, g => g.Sum(l => l.Debit - l.Credit));
    }

    /// <summary>仕訳だけから、期間 [from, toExclusive) の科目ごとの合計を求める。月次残高を使わない基準の値（0 の行は除く）。</summary>
    private static async Task<List<(int AccountId, decimal Debit, decimal Credit)>> JournalSumsAsync(
        BusinessCoreDbContext db, DateOnly? from, DateOnly toExclusive, int? customer, int? account)
    {
        var rows = await db.JournalEntries.Where(j => (from == null || j.EntryDate >= from) && j.EntryDate < toExclusive)
            .SelectMany(j => j.Lines).Where(l => (customer == null || l.CustomerId == customer) && (account == null || l.AccountId == account))
            .GroupBy(l => l.AccountId)
            .Select(g => new { AccountId = g.Key, Debit = g.Sum(l => l.Debit), Credit = g.Sum(l => l.Credit) }).ToListAsync();
        return rows.Where(r => r.Debit != 0 || r.Credit != 0).OrderBy(r => r.AccountId).Select(r => (r.AccountId, r.Debit, r.Credit)).ToList();
    }

    [Fact]
    public async Task 売掛金の全期間と日付より前と日付以前の残高は仕訳から直接求めた値と同じになる()
    {
        var seed = await SeedAsync();
        await DbAsync(async db =>
        {
            var all = await ReceivableLedger.Total(db).GroupBy(l => l.CustomerId)
                .Select(g => new { CustomerId = g.Key, Balance = g.Sum(l => l.Amount) }).ToListAsync();
            Assert.Equal(await ReceivableFromJournalsAsync(db, seed.Receivable, null), all.ToDictionary(a => a.CustomerId, a => a.Balance));

            foreach (var day in Days)
            {
                var before = await ReceivableLedger.Before(db, day).GroupBy(l => l.CustomerId)
                    .Select(g => new { CustomerId = g.Key, Balance = g.Sum(l => l.Amount) }).ToListAsync();
                Assert.Equal(await ReceivableFromJournalsAsync(db, seed.Receivable, day.AddDays(-1)), before.ToDictionary(a => a.CustomerId, a => a.Balance));
            }

            // 「その日以前」。最大の日付は全期間の意味。
            foreach (var day in Days.Append(DateOnly.MaxValue))
            {
                var through = await ReceivableLedger.Through(db, day).GroupBy(l => l.CustomerId)
                    .Select(g => new { CustomerId = g.Key, Balance = g.Sum(l => l.Amount) }).ToListAsync();
                Assert.Equal(await ReceivableFromJournalsAsync(db, seed.Receivable, day), through.ToDictionary(a => a.CustomerId, a => a.Balance));
            }

            // 得意先ごとの相関サブクエリ（Select の中）。
            var expected = await ReceivableFromJournalsAsync(db, seed.Receivable, null);
            var one = await db.Customers.Where(c => c.Id == seed.C1 || c.Id == seed.C2 || c.Id == seed.C4)
                .Select(c => new { c.Id, Balance = ReceivableLedger.Total(db).Where(l => l.CustomerId == c.Id).Sum(l => l.Amount) }).ToListAsync();
            Assert.All(one, o => Assert.Equal(expected.GetValueOrDefault(o.Id), o.Balance));
            return 0;
        });
    }

    [Fact]
    public async Task 残高が0でない得意先を探す相関サブクエリは月をまたいで0に戻る得意先と仕訳のない得意先を外す()
    {
        var seed = await SeedAsync();
        await DbAsync(async db =>
        {
            // 請求先の候補や得意先の変更の確認と同じ形（Where の中で Sum != 0）。
            var ids = await db.Customers.Where(c => c.Id == seed.C1 || c.Id == seed.C2 || c.Id == seed.C3 || c.Id == seed.C4)
                .Where(c => ReceivableLedger.Total(db).Where(l => l.CustomerId == c.Id).Sum(l => l.Amount) != 0)
                .Select(c => c.Id).OrderBy(i => i).ToListAsync();
            Assert.Equal([seed.C1, seed.C2], ids);
            return 0;
        });
    }

    [Fact]
    public async Task 得意先の範囲に絞った前期繰越は仕訳から直接求めた値と同じになる()
    {
        var seed = await SeedAsync();
        await DbAsync(async db =>
        {
            // 得意先元帳の前期繰越と同じ形（Before に EXISTS をかけてから GroupBy）。
            var scope = db.Customers.Where(c => c.Id == seed.C1 || c.Id == seed.C3);
            foreach (var day in Days)
            {
                var actual = await ReceivableLedger.Before(db, day).Where(l => scope.Any(c => c.Id == l.CustomerId))
                    .GroupBy(l => l.CustomerId).Select(g => new { CustomerId = g.Key, Balance = g.Sum(l => l.Amount) }).ToListAsync();
                var expected = (await ReceivableFromJournalsAsync(db, seed.Receivable, day.AddDays(-1)))
                    .Where(e => e.Key == seed.C1 || e.Key == seed.C3).ToDictionary(e => e.Key, e => e.Value);
                Assert.Equal(expected, actual.ToDictionary(a => a.CustomerId, a => a.Balance));
            }

            return 0;
        });
    }

    [Fact]
    public async Task 科目ごとの合計は期間のどの端でも得意先と科目の絞り込みでも仕訳から直接求めた値と同じになる()
    {
        var seed = await SeedAsync();
        var froms = new DateOnly?[] { null, new(2031, 12, 31), new(2032, 1, 1), new(2032, 2, 15), new(2032, 3, 1), new(2032, 4, 1) };
        var tos = new DateOnly[] { new(2032, 1, 1), new(2032, 2, 15), new(2032, 2, 29), new(2032, 3, 31), new(2032, 4, 1), new(2032, 6, 30) };
        var filters = new (int? Customer, int? Account)[]
        {
            (null, null), (seed.C1, null), (seed.C2, null), (seed.C4, null), (null, seed.Receivable), (seed.C1, seed.Receivable), (seed.C3, seed.Receivable), (null, seed.Revenue),
        };
        await DbAsync(async db =>
        {
            foreach (var (customer, account) in filters)
            {
                foreach (var from in froms)
                {
                    foreach (var toExclusive in tos)
                    {
                        var actual = (await BalanceSums.SumAsync(db, from, toExclusive, customer, account, CancellationToken.None))
                            .Where(a => a.Debit != 0 || a.Credit != 0).OrderBy(a => a.AccountId).Select(a => (a.AccountId, a.Debit, a.Credit)).ToList();
                        Assert.Equal(await JournalSumsAsync(db, from, toExclusive, customer, account), actual);
                    }
                }
            }

            return 0;
        });
    }

    [Fact]
    public async Task 貸倒引当金の残高は日付が月の途中でも月末でも最大の日付でも仕訳から直接求めた値と同じになる()
    {
        var seed = await SeedAsync();
        await DbAsync(async db =>
        {
            foreach (var day in Days.Append(DateOnly.MaxValue))
            {
                var lines = await db.JournalEntries.Where(j => j.EntryDate <= day).SelectMany(j => j.Lines)
                    .Where(l => l.AccountId == seed.Allowance).Select(l => new { l.Debit, l.Credit }).ToListAsync();
                Assert.Equal(lines.Sum(l => l.Credit - l.Debit), await AllowanceBalance.AsOfAsync(db, day, CancellationToken.None));
            }

            return 0;
        });
    }

    [Theory]
    [InlineData(2032, 2, 29)]
    [InlineData(2032, 2, 15)]
    [InlineData(2032, 3, 31)]
    [InlineData(2032, 1, 1)]
    public async Task 年齢表の発生月ごとの金額は月末でも月の途中でも仕訳から直接求めた値と同じになる(int year, int month, int day)
    {
        var seed = await SeedAsync();
        var end = new DateOnly(year, month, day);
        var aged = await WithAsync(sp => sp.GetRequiredService<ReceivableAgingService>().AgeAsync(new DateOnly(year, month, 1), end, CancellationToken.None));
        await DbAsync(async db =>
        {
            // 仕訳だけから、得意先ごとに月ごとの借方と貸方の合計を求め、同じ充当の計算に通す（赤伝の付け替えはこの表では起きない）。
            var lines = await db.JournalEntries.Where(j => j.EntryDate <= end).SelectMany(j => j.Lines.Select(l => new { j.EntryDate, l.AccountId, l.CustomerId, l.Debit, l.Credit }))
                .Where(l => l.AccountId == seed.Receivable && l.CustomerId != null).ToListAsync();
            foreach (var customer in new[] { seed.C1, seed.C2, seed.C3, seed.C4 })
            {
                var mine = lines.Where(l => l.CustomerId == customer).ToList();
                var expected = ReceivableAging.Allocate(
                    mine.Sum(l => l.Credit),
                    mine.GroupBy(l => ReceivableAging.MonthsBefore(new DateOnly(year, month, 1), l.EntryDate.Year, l.EntryDate.Month))
                        .ToDictionary(g => g.Key, g => g.Sum(l => l.Debit)));
                Assert.Equal(expected, aged.GetValueOrDefault(customer) ?? new AgingBuckets());
            }

            return 0;
        });
    }

    [Theory]
    [InlineData(2032, 2, 10, 2032, 3, 20, false)]
    [InlineData(2032, 4, 5, 2032, 4, 30, false)]
    [InlineData(2032, 4, 1, 2032, 4, 30, true)]
    [InlineData(2032, 1, 1, 2032, 3, 31, true)]
    public async Task 試算表と元帳の繰越は期首をまたぐ期間でも仕訳から直接求めた値と同じになる(
        int fromYear, int fromMonth, int fromDay, int toYear, int toMonth, int toDay, bool withCustomer)
    {
        var seed = await SeedAsync();
        var period = new LedgerPeriod(new DateOnly(fromYear, fromMonth, fromDay), new DateOnly(toYear, toMonth, toDay));
        int? customer = withCustomer ? seed.C1 : null;
        await WithAsync(async sp =>
        {
            var db = sp.GetRequiredService<BusinessCoreDbContext>();
            var ledger = sp.GetRequiredService<LedgerService>();
            var yearStart = (await sp.GetRequiredService<FiscalCalendar>().ContainingAsync(period.From)).Start;
            var accounts = await db.Accounts.AsNoTracking().ToListAsync();
            AccountSum[] Sums(List<(int AccountId, decimal Debit, decimal Credit)> rows) => [.. rows.Select(r => new AccountSum(r.AccountId, r.Debit, r.Credit))];
            var expected = TrialBalance.Calculate(
                accounts,
                Sums(await JournalSumsAsync(db, null, yearStart, customer, null)),
                Sums(await JournalSumsAsync(db, yearStart, period.From, customer, null)),
                Sums(await JournalSumsAsync(db, period.From, period.To.AddDays(1), customer, null)));

            if (customer is null)
            {
                var trial = await ledger.GetTrialBalanceAsync(period);
                Assert.Equal(
                    expected.Where(r => r.HasActivity).Select(r => (r.Account.Code, r.Carried, r.PeriodDebit, r.PeriodCredit)),
                    trial.Rows.Select(r => (r.Account.Code, r.Carried, r.PeriodDebit, r.PeriodCredit)));
            }

            // 元帳は1つの科目だけ読む。繰越利益剰余金は全科目から求めるので、その元帳も確かめる。
            foreach (var code in new[] { SystemAccountCodes.AccountsReceivable, SystemAccountCodes.AllowanceForDoubtfulAccounts, SystemAccountCodes.RetainedEarnings, SystemAccountCodes.Cash })
            {
                var view = await ledger.GetLedgerAsync(code, period, customer);
                Assert.Equal(expected.Single(r => r.Account.Code == code).Carried, Assert.IsType<LedgerView>(view).Carried);
            }

            Assert.Null(await ledger.GetLedgerAsync("NO-SUCH", period, customer));
            return 0;
        });
    }

    [Fact]
    public async Task 仕訳明細の得意先に0は入れられない()
    {
        // 月次残高は補助なしを 0 で持つので、0 が入ると補助なしの行と混ざる。DB の制約で防ぐ。
        var seed = await SeedAsync();
        await DbAsync(async db =>
        {
            db.JournalEntries.Add(Entry(new DateOnly(2032, 5, 1), seed.Receivable, seed.Allowance, 10, seed.C1));
            await db.SaveChangesAsync();
            return 0;
        });
        var ex = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => DbAsync(async db =>
        {
            await db.Database.ExecuteSqlRawAsync("UPDATE [JournalLines] SET [CustomerId] = 0 WHERE [Id] = (SELECT MAX([Id]) FROM [JournalLines] WHERE [CustomerId] IS NOT NULL)");
            return 0;
        }));
        Assert.Contains("CK_JournalLines_CustomerId", ex.Message, StringComparison.Ordinal);
    }
}
