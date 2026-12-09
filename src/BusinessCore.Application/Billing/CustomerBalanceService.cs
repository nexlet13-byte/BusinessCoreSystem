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
public sealed record CustomerBalance(
    string BillingCode, string BillingName, string ScheduleLabel, decimal Receivable,
    DateOnly? LastClosingDate, decimal? LastBilled, DateOnly? LastDueDate, decimal ReceivedSince, decimal UnbilledSales,
    DateOnly? NextClosingDate)
{
    /// <summary>直近の請求額のうち、まだ入金されていない金額。</summary>
    public decimal? UnpaidBilled => LastBilled - ReceivedSince;
}

public sealed class CustomerBalanceService(IAppDbContext db, TimeProvider timeProvider)
{
    /// <summary>請求先がある得意先は、請求先の状況を返す。得意先がなければ null。</summary>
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

        DateOnly? next = null;
        if (customer.ClosingType == ClosingType.Monthly)
        {
            // 今日が締日で、すでに締めていれば、その次の締日。
            var today = timeProvider.Today();
            var from = last is not null && last.ClosingDate >= today ? last.ClosingDate.AddDays(1) : today;
            next = customer.ClosingSchedule.ClosingDateFor(from);
        }

        return new CustomerBalance(
            customer.Code, customer.Name, customer.ClosingSchedule.Label, receivable,
            last?.ClosingDate, last?.BilledAmount, last?.DueDate, received, unbilled, next);
    }
}
