using BusinessCore.Application.Accounting;
using BusinessCore.Application.Billing;
using BusinessCore.Domain.Accounting;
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

    /// <summary>得意先を2社と、売掛金・現金・貸倒引当金の科目 Id を用意し、月をまたぐ仕訳（赤仕訳・貸方・補助なしを含む）を登録する。</summary>
    /// <returns>得意先の Id 2つと、売掛金・現金・引当金の科目の Id。</returns>
    private async Task<(int C1, int C2, int Receivable, int Cash, int Allowance)> SeedAsync()
    {
        // 同じデータベースで何度も呼ばれるので、得意先のコードは毎回変える。
        var n = Interlocked.Increment(ref _seedCounter);
        var c1 = new Customer { Code = $"T-MR{n}A", Name = $"読み取りテスト{n}A" };
        var c2 = new Customer { Code = $"T-MR{n}B", Name = $"読み取りテスト{n}B" };
        return await DbAsync(async db =>
        {
            db.AddRange(c1, c2);
            await db.SaveChangesAsync();
            var ids = await db.Accounts.Where(a => a.Code == SystemAccountCodes.AccountsReceivable
                || a.Code == SystemAccountCodes.AllowanceForDoubtfulAccounts || a.Code == "1110")
                .ToDictionaryAsync(a => a.Code, a => a.Id);
            var (receivable, allowance, cash) = (ids[SystemAccountCodes.AccountsReceivable], ids[SystemAccountCodes.AllowanceForDoubtfulAccounts], ids["1110"]);
            db.JournalEntries.AddRange(
                Entry(new DateOnly(2031, 12, 31), receivable, cash, 1_000, c1.Id),
                Entry(new DateOnly(2032, 1, 1), receivable, cash, 200, c1.Id),
                Entry(new DateOnly(2032, 1, 31), cash, receivable, 50, null, c1.Id),
                Entry(new DateOnly(2032, 2, 1), receivable, cash, 3_000, c2.Id),
                Entry(new DateOnly(2032, 2, 15), receivable, cash, -70, c1.Id),
                Entry(new DateOnly(2032, 2, 29), receivable, cash, 400, c1.Id),
                Entry(new DateOnly(2032, 3, 1), cash, receivable, 600, null, c2.Id),
                Entry(new DateOnly(2032, 3, 15), receivable, cash, 5, c2.Id),
                Entry(new DateOnly(2032, 3, 31), receivable, cash, 9_000, c1.Id),
                Entry(new DateOnly(2032, 4, 1), receivable, cash, 7, c1.Id),
                Entry(new DateOnly(2032, 1, 20), cash, allowance, 800, null),
                Entry(new DateOnly(2032, 2, 29), allowance, cash, 100, null),
                Entry(new DateOnly(2032, 3, 10), cash, allowance, 30, null));
            await db.SaveChangesAsync();
            return (c1.Id, c2.Id, receivable, cash, allowance);
        });
    }

    /// <summary>仕訳だけから、売掛金の得意先ごとの残高（借方 − 貸方）を日付より前で求める。月次残高を使わない基準の値。</summary>
    private static async Task<Dictionary<int, decimal>> ReceivableFromJournalsAsync(BusinessCoreDbContext db, int receivable, DateOnly? before)
    {
        var lines = await db.JournalEntries.Where(j => before == null || j.EntryDate < before)
            .SelectMany(j => j.Lines).Where(l => l.AccountId == receivable && l.CustomerId != null)
            .Select(l => new { CustomerId = l.CustomerId!.Value, l.Debit, l.Credit }).ToListAsync();
        return lines.GroupBy(l => l.CustomerId).ToDictionary(g => g.Key, g => g.Sum(l => l.Debit - l.Credit));
    }

    [Fact]
    public async Task 売掛金の全期間と日付より前の残高は仕訳から直接求めた値と同じになる()
    {
        var (c1, c2, receivable, _, _) = await SeedAsync();
        await DbAsync(async db =>
        {
            var all = await ReceivableLedger.Total(db).GroupBy(l => l.CustomerId)
                .Select(g => new { CustomerId = g.Key, Balance = g.Sum(l => l.Amount) }).ToListAsync();
            Assert.Equal(await ReceivableFromJournalsAsync(db, receivable, null), all.ToDictionary(a => a.CustomerId, a => a.Balance));

            foreach (var day in Days)
            {
                var actual = await ReceivableLedger.Before(db, day).GroupBy(l => l.CustomerId)
                    .Select(g => new { CustomerId = g.Key, Balance = g.Sum(l => l.Amount) }).ToListAsync();
                Assert.Equal(await ReceivableFromJournalsAsync(db, receivable, day), actual.ToDictionary(a => a.CustomerId, a => a.Balance));
            }

            // 得意先を絞っても同じ（相関サブクエリの形）。
            var one = await db.Customers.Where(c => c.Id == c1 || c.Id == c2)
                .Select(c => new { c.Id, Balance = ReceivableLedger.Total(db).Where(l => l.CustomerId == c.Id).Sum(l => l.Amount) }).ToListAsync();
            var expected = await ReceivableFromJournalsAsync(db, receivable, null);
            Assert.All(one, o => Assert.Equal(expected[o.Id], o.Balance));
            return 0;
        });
    }

    [Fact]
    public async Task 科目ごとの合計は期間のどの端でも仕訳から直接求めた値と同じになる()
    {
        var (c1, _, _, _, _) = await SeedAsync();
        await DbAsync(async db =>
        {
            foreach (var customer in new int?[] { null, c1 })
            {
                foreach (var from in new DateOnly?[] { null }.Concat(Days.Select(d => (DateOnly?)d)))
                {
                    foreach (var toExclusive in Days)
                    {
                        var actual = await BalanceSums.SumAsync(db, from, toExclusive, customer, CancellationToken.None);
                        var expected = await db.JournalEntries.Where(j => (from == null || j.EntryDate >= from) && j.EntryDate < toExclusive)
                            .SelectMany(j => j.Lines).Where(l => customer == null || l.CustomerId == customer)
                            .GroupBy(l => l.AccountId)
                            .Select(g => new { AccountId = g.Key, Debit = g.Sum(l => l.Debit), Credit = g.Sum(l => l.Credit) }).ToListAsync();
                        Assert.Equal(
                            expected.OrderBy(e => e.AccountId).Select(e => (e.AccountId, e.Debit, e.Credit)),
                            actual.Where(a => a.Debit != 0 || a.Credit != 0).OrderBy(a => a.AccountId).Select(a => (a.AccountId, a.Debit, a.Credit)));
                    }
                }
            }

            return 0;
        });
    }

    [Fact]
    public async Task 貸倒引当金の残高は日付が月の途中でも月末でも仕訳から直接求めた値と同じになる()
    {
        var (_, _, _, _, allowance) = await SeedAsync();
        await DbAsync(async db =>
        {
            foreach (var day in Days)
            {
                var lines = await db.JournalEntries.Where(j => j.EntryDate <= day).SelectMany(j => j.Lines)
                    .Where(l => l.AccountId == allowance).Select(l => new { l.Debit, l.Credit }).ToListAsync();
                Assert.Equal(lines.Sum(l => l.Credit - l.Debit), await AllowanceBalance.AsOfAsync(db, day, CancellationToken.None));
            }

            return 0;
        });
    }

    [Fact]
    public async Task 年齢表の月ごとの集計は月末まで仕訳から直接求めた値と同じになる()
    {
        var (c1, c2, _, _, _) = await SeedAsync();
        var aged = await WithAsync(sp => sp.GetRequiredService<ReceivableAgingService>().AgeAsync(new DateOnly(2032, 3, 1), new DateOnly(2032, 3, 31), CancellationToken.None));
        // 売掛金の残高（借方 − 貸方）は、年齢表の分けた金額の合計と同じ。
        var expected = await DbAsync(async db => await ReceivableFromJournalsAsync(db, await db.Accounts.Where(a => a.Code == SystemAccountCodes.AccountsReceivable).Select(a => a.Id).SingleAsync(), new DateOnly(2032, 4, 1)));
        Assert.Equal(expected[c1], aged[c1].Total);
        Assert.Equal(expected[c2], aged[c2].Total);
    }
}
