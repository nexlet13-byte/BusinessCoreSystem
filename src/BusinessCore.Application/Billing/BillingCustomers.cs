using BusinessCore.Application.Abstractions;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Billing;

/// <summary>
/// 請求先として扱う得意先を選ぶ条件。
/// 請求先を持たない得意先に加えて、後から請求先を付けた得意先でも、それまでの未請求の売上・入金や売掛金が残っていれば含める
/// （付け替えで残高が締めにも入金にも出てこなくなるのを防ぐ）。
/// </summary>
internal static class BillingCustomers
{
    /// <summary>請求先として扱う得意先の問い合わせを作る。現金の得意先は、請求書を作らないので含めない。</summary>
    /// <param name="db">データベース。</param>
    /// <returns>得意先の問い合わせ。</returns>
    public static IQueryable<Customer> Query(IAppDbContext db)
        => db.Customers.Where(c => c.SettlementType == SettlementType.Credit).Where(c => c.BillingCustomerId == null
            || db.SalesSlips.Any(s => s.BillingCustomerId == c.Id && s.InvoiceId == null && s.BillingDate != null
                && (s.Status == SalesSlipStatus.Posted || s.Status == SalesSlipStatus.Reversed))
            || db.Receipts.Any(r => r.CustomerId == c.Id && r.InvoiceId == null && r.SalesSlipId == null)
            // まだ締めに使っていない開始残高（月末残高が0でも、請求残高は最初の締めに必要）。
            || (db.OpeningBalances.Any(o => o.CustomerId == c.Id && o.Status == OpeningBalanceStatus.Active)
                && !db.Invoices.Any(i => i.CustomerId == c.Id && i.Status == InvoiceStatus.Issued))
            || (from entry in db.JournalEntries
                from line in entry.Lines
                join account in db.Accounts on line.AccountId equals account.Id
                where account.Code == SystemAccountCodes.AccountsReceivable && line.CustomerId == c.Id
                select line.Debit - line.Credit).Sum() != 0);

    /// <summary>指定した得意先が請求先として扱われるかを返す。</summary>
    /// <param name="db">データベース。</param>
    /// <param name="customerId">得意先の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>請求先なら true。</returns>
    public static Task<bool> IsBillingCustomerAsync(IAppDbContext db, int customerId, CancellationToken ct)
        => Query(db).AnyAsync(c => c.Id == customerId, ct);
}
