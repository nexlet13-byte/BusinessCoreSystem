using BusinessCore.Application.Abstractions;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Masters;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Billing;

/// <summary>入力画面に出す、請求先の取引状況。</summary>
/// <param name="Receivable">仕訳から求めた現在の売掛金の残高（未請求の売上を含む）。</param>
/// <param name="LastBilled">直近の請求額。まだ締めていなければ null。</param>
/// <param name="ReceivedSince">直近の締めの後の（まだ請求書に載せていない）入金。</param>
/// <param name="NextClosingDate">次の締日。都度締めは null。</param>
/// <param name="BillingCode">請求先の得意先コード。</param>
/// <param name="BillingName">請求先の名称。</param>
/// <param name="ScheduleLabel">締日の表示。</param>
/// <param name="LastClosingDate">直近の締日。</param>
/// <param name="LastDueDate">直近の支払期限。</param>
/// <param name="UnbilledSales">まだ請求していない売上（税込）。</param>
public sealed record CustomerBalance(
    string BillingCode, string BillingName, string ScheduleLabel, decimal Receivable,
    DateOnly? LastClosingDate, decimal? LastBilled, DateOnly? LastDueDate, decimal ReceivedSince, decimal UnbilledSales,
    DateOnly? NextClosingDate)
{
    /// <summary>直近の請求額のうち、まだ入金されていない金額。</summary>
    public decimal? UnpaidBilled => LastBilled - ReceivedSince;
}

/// <summary>請求先の取引状況の照会。</summary>
/// <param name="db">データベース。</param>
/// <param name="timeProvider">現在時刻の提供元。</param>
public sealed class CustomerBalanceService(IAppDbContext db, TimeProvider timeProvider)
{
    /// <summary>請求先がある得意先は、請求先の状況を返す。得意先がなければ null。</summary>
    /// <param name="customerId">得意先の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>取引状況（得意先がなければ null）。</returns>
    public async Task<CustomerBalance?> GetAsync(int customerId, CancellationToken ct = default)
    {
        var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == customerId, ct);
        if (customer is null)
        {
            return null;
        }

        if (customer.BillingCustomerId is { } billingId && !await BillingCustomers.IsBillingCustomerAsync(db, customer.Id, ct))
        {
            customer = await db.Customers.AsNoTracking().SingleAsync(c => c.Id == billingId, ct);
        }

        var id = customer.Id;
        var receivable = await (
            from entry in db.JournalEntries
            from line in entry.Lines
            join account in db.Accounts on line.AccountId equals account.Id
            where account.Code == SystemAccountCodes.AccountsReceivable && line.CustomerId == id
            select line.Debit - line.Credit).SumAsync(ct);

        var last = await db.Invoices.AsNoTracking()
            .Where(i => i.CustomerId == id && i.Status == InvoiceStatus.Issued)
            .OrderByDescending(i => i.ClosingDate).ThenByDescending(i => i.InvoiceNumber)
            .FirstOrDefaultAsync(ct);
        var received = await db.Receipts.Where(r => r.CustomerId == id && r.InvoiceId == null).SumAsync(r => r.Total, ct);
        var unbilled = await db.SalesSlips
            .Where(s => s.BillingCustomerId == id && s.InvoiceId == null && s.SalesDate != null)
            .SumAsync(s => s.AmountExcludingTax + s.TaxAmount, ct);

        // まだ締めていなければ、開始残高の請求残高を、直近の請求額として扱う。
        var opening = last is not null ? null : await db.OpeningBalances.AsNoTracking()
            .FirstOrDefaultAsync(o => o.CustomerId == id && o.Status == OpeningBalanceStatus.Active, ct);

        DateOnly? next = null;
        if (customer.ClosingType == ClosingType.Monthly)
        {
            // 今日が締日で、すでに締めていれば、その次の締日。
            var today = timeProvider.Today();
            var closed = last?.ClosingDate ?? opening?.CutoverDate;
            var from = closed >= today ? closed.Value.AddDays(1) : today;
            next = customer.ClosingSchedule.ClosingDateFor(from);
        }

        return new CustomerBalance(
            customer.Code, customer.Name, customer.ClosingSchedule.Label, receivable,
            last?.ClosingDate ?? opening?.ClosingDate, last?.BilledAmount ?? opening?.BillingBalance, last?.DueDate,
            received + (opening?.ReceivedAfterClosing ?? 0),
            unbilled + (opening?.MigrationSales ?? 0), next);
    }
}
