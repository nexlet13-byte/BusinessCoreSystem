using BusinessCore.Application.Abstractions;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Infrastructure.Persistence;
using BusinessCore.Infrastructure.Persistence.Seed;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>デモデータの履歴（前年同期比などの確認用に、過去2年分の取引を入れる）の確認。</summary>
public class DemoHistoryTests(BusinessCoreWebFactory factory) : IClassFixture<BusinessCoreWebFactory>
{
    [Fact]
    public async Task 履歴を入れると24か月前から毎月の売上があり仕訳と売掛金の残高が整合する()
    {
        var seeder = factory.Services.GetRequiredService<DemoDataSeeder>();
        await seeder.SeedAsync(includeHistory: true);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>();
        // シーダーと同じ日付（日本時間の今日）を使う。サーバーの時刻帯に左右されない。
        var today = scope.ServiceProvider.GetRequiredService<TimeProvider>().Today();
        var thisMonth = new DateOnly(today.Year, today.Month, 1);

        // 24か月前から今月まで、どの月にも売上がある。
        var months = (await db.SalesSlips.AsNoTracking().Where(s => s.SalesDate != null && s.ReversalOfId == null)
            .Select(s => s.SalesDate!.Value).ToListAsync()).Select(d => new DateOnly(d.Year, d.Month, 1)).Distinct().ToHashSet();
        for (var m = 24; m >= 0; m--)
        {
            Assert.Contains(thisMonth.AddMonths(-m), months);
        }

        // 前年だけの取引先（つばき商事）と、今年だけの取引先（ひので珈琲店）がある。
        var tsubaki = await db.SalesSlips.AsNoTracking().Where(s => s.SalesDate != null && db.Customers.Any(c => c.Id == s.CustomerId && c.Code == "C0006"))
            .Select(s => s.SalesDate!.Value).ToListAsync();
        Assert.Contains(tsubaki, d => d < thisMonth.AddMonths(-12));
        var hinode = await db.SalesSlips.AsNoTracking().Where(s => s.SalesDate != null && db.Customers.Any(c => c.Id == s.CustomerId && c.Code == "C0005"))
            .Select(s => s.SalesDate!.Value).ToListAsync();
        Assert.DoesNotContain(hinode, d => d < thisMonth.AddMonths(-12));
        Assert.Contains(hinode, d => d >= thisMonth.AddMonths(-12));

        // 入金のない得意先を作らない（残高が積み上がると、年齢表や前回請求額がデモとして不自然になる）。
        var receiptCounts = await db.Receipts.AsNoTracking()
            .Join(db.Customers, r => r.CustomerId, c => c.Id, (r, c) => c.Code).GroupBy(code => code)
            .Select(g => new { Code = g.Key, Count = g.Count() }).ToListAsync();
        Assert.True(receiptCounts.Single(r => r.Code == "C0007").Count >= 20);
        Assert.True(receiptCounts.Single(r => r.Code == "C0006").Count >= 10);
        Assert.True(receiptCounts.Single(r => r.Code == "C0005").Count >= 6);

        // 仕訳の貸借が一致し、売掛金の残高が「直近の請求額 ＋ 未請求の売上 − 未請求の入金」と一致する（デモデータと同じ確認）。
        var journals = await db.JournalEntries.AsNoTracking().Include(j => j.Lines).ToListAsync();
        Assert.All(journals, j => Assert.Equal(j.TotalDebit, j.TotalCredit));
        var receivable = await (
            from j in db.JournalEntries
            from l in j.Lines
            join a in db.Accounts on l.AccountId equals a.Id
            where a.Code == SystemAccountCodes.AccountsReceivable
            select l.Debit - l.Credit).SumAsync();
        var invoices = await db.Invoices.AsNoTracking().Where(i => i.Status == InvoiceStatus.Issued).ToListAsync();
        var billed = invoices.GroupBy(i => i.CustomerId)
            .Sum(g => g.OrderBy(i => i.ClosingDate).ThenBy(i => i.InvoiceNumber).Last().BilledAmount);
        var unbilledSales = await db.SalesSlips.Where(s => s.InvoiceId == null && s.SalesDate != null)
            .SumAsync(s => s.AmountExcludingTax + s.TaxAmount);
        var unbilledReceipts = await db.Receipts.Where(r => r.InvoiceId == null).SumAsync(r => r.Total);
        Assert.Equal(receivable, billed + unbilledSales - unbilledReceipts);

        // 2回目は何も増えない。
        var orders = await db.SalesOrders.CountAsync();
        await seeder.SeedAsync(includeHistory: true);
        Assert.Equal(orders, await db.SalesOrders.CountAsync());
    }
}
