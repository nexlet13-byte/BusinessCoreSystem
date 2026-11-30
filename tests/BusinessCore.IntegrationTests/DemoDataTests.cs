using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Sales;
using BusinessCore.Infrastructure.Persistence;
using BusinessCore.Infrastructure.Persistence.Seed;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

public class DemoDataTests(BusinessCoreWebFactory factory) : IClassFixture<BusinessCoreWebFactory>
{
    [Fact]
    public async Task デモデータは一度だけ作られ仕訳と売掛金の残高が整合する()
    {
        var seeder = factory.Services.GetRequiredService<DemoDataSeeder>();

        // 以前の単位から移行した DB のように、単位がそろっていなくても作れる。
        await using (var setup = factory.Services.CreateAsyncScope())
        {
            var context = setup.ServiceProvider.GetRequiredService<BusinessCoreDbContext>();
            context.Units.RemoveRange(await context.Units.Where(u => u.Name == "本").ToListAsync());
            await context.SaveChangesAsync();
        }

        await seeder.SeedAsync();

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>();
        var orders = await db.SalesOrders.CountAsync();
        Assert.True(orders >= 15);
        foreach (var status in Enum.GetValues<SalesOrderStatus>())
        {
            Assert.True(await db.SalesOrders.AnyAsync(o => o.Status == status), $"受注の状態 {status} がない");
        }

        foreach (var status in new[] { SalesSlipStatus.AwaitingAcceptance, SalesSlipStatus.Posted, SalesSlipStatus.Reversed })
        {
            Assert.True(await db.SalesSlips.AnyAsync(s => s.Status == status), $"伝票の状態 {status} がない");
        }

        Assert.True(await db.Invoices.CountAsync() >= 6);
        Assert.True(await db.Receipts.CountAsync() >= 5);

        var journals = await db.JournalEntries.AsNoTracking().Include(j => j.Lines).ToListAsync();
        Assert.All(journals, j => Assert.Equal(j.TotalDebit, j.TotalCredit));

        // 売掛金の残高 ＝ 請求先ごとの直近の請求額 ＋ 未請求の売上（税込）－ 未請求の入金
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
        var unbilledReceipts = await db.Receipts.Where(r => r.InvoiceId == null).SumAsync(r => r.Amount + r.Fee);
        Assert.Equal(receivable, billed + unbilledSales - unbilledReceipts);

        await seeder.SeedAsync();
        Assert.Equal(orders, await db.SalesOrders.CountAsync());
    }
}
