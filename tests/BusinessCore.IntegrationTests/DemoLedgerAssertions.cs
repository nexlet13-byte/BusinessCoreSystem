using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.IntegrationTests;

/// <summary>デモデータの会計の整合の確認（デモデータの作成と、履歴の追加の両方のテストで使う）。</summary>
internal static class DemoLedgerAssertions
{
    /// <summary>
    /// 仕訳の貸借がすべて一致し、売掛金の残高が「請求先ごとの直近の請求額 ＋ 未請求の売上（税込）－ 未請求の入金」と一致することを確かめる。
    /// </summary>
    /// <param name="db">確認する DB。</param>
    /// <returns>確認が終わったら完了するタスク。</returns>
    public static async Task AssertConsistentAsync(BusinessCoreDbContext db)
    {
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
        var unbilledReceipts = await db.Receipts.Where(r => r.InvoiceId == null).SumAsync(r => r.Total);
        Assert.Equal(receivable, billed + unbilledSales - unbilledReceipts);
    }
}
