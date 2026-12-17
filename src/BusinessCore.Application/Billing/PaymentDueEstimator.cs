using BusinessCore.Application.Abstractions;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Masters;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Billing;

/// <summary>入金予定日の見込み。</summary>
/// <param name="BillingDate">見込みの請求日（決まらないときは null）。</param>
/// <param name="ClosingDate">その請求日が載る締日（見込み）。</param>
/// <param name="DueDate">見込みの入金予定日。</param>
/// <param name="Message">日付を出せないときの理由、または補足。</param>
public sealed record DueDateForecast(DateOnly? BillingDate, DateOnly? ClosingDate, DateOnly? DueDate, string? Message = null);

/// <summary>
/// 請求書を発行する前の、入金予定日の見込み。
/// 請求書と同じ計算（請求日が属する締日 → 得意先の支払条件 → 休日の調整）で求める。
/// すでに請求書を発行した締日（開始残高の切替日を含む）以前の請求日は、次の締めに載るので、次の締日で求める。
/// </summary>
/// <param name="db">データベース。</param>
/// <param name="timeProvider">現在時刻の提供元。</param>
public sealed class PaymentDueEstimator(IAppDbContext db, TimeProvider timeProvider)
{
    /// <summary>締日から、入金予定日を求める（請求書と同じ計算）。</summary>
    /// <param name="billingCustomer">請求先の得意先。</param>
    /// <param name="closingDate">締日。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>休日を調整した入金予定日。</returns>
    public async Task<DateOnly> DueDateAsync(Customer billingCustomer, DateOnly closingDate, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(billingCustomer);
        var company = await db.CompanyProfiles.AsNoTracking().OrderBy(p => p.Id).FirstOrDefaultAsync(ct);
        var calendar = new WorkingDayCalendar(await db.Holidays.AsNoTracking().Select(h => h.Date).ToListAsync(ct));
        return billingCustomer.PaymentDueDateFor(closingDate, calendar, company?.HolidayAdjustment ?? HolidayAdjustment.Next);
    }

    /// <summary>請求日が載る締日と、入金予定日を見込む。</summary>
    /// <param name="billingCustomerId">請求先の得意先の Id。</param>
    /// <param name="billingDate">請求日。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>見込み。請求先が見つからなければ null。</returns>
    public async Task<DueDateForecast?> ForBillingDateAsync(int billingCustomerId, DateOnly billingDate, CancellationToken ct = default)
    {
        var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == billingCustomerId, ct);
        if (customer is null)
        {
            return null;
        }

        var lastInvoiceDate = await db.Invoices.AsNoTracking()
            .Where(i => i.CustomerId == billingCustomerId && i.Status == InvoiceStatus.Issued)
            .Select(i => (DateOnly?)i.ClosingDate)
            .MaxAsync(ct);

        DateOnly closing;
        if (customer.ClosingSchedule.Type == ClosingType.PerTransaction)
        {
            // 都度締めの請求日は、伝票の請求日・前回の請求日・まだ請求書に載せていない入金日の遅い日（締め方は ClosingService と同じ）。
            var lastReceiptDate = await db.Receipts.AsNoTracking()
                .Where(r => r.CustomerId == billingCustomerId && r.InvoiceId == null && r.SalesSlipId == null)
                .Select(r => (DateOnly?)r.ReceiptDate)
                .MaxAsync(ct);
            closing = new[] { billingDate, lastInvoiceDate ?? billingDate, lastReceiptDate ?? billingDate }.Max();
        }
        else
        {
            // すでに請求書を発行した締日（なければ開始残高の切替日）以前の請求日は、次の締めに載る。
            var lastClosed = lastInvoiceDate
                ?? await db.OpeningBalances.AsNoTracking()
                    .Where(o => o.CustomerId == billingCustomerId && o.Status == OpeningBalanceStatus.Active)
                    .Select(o => (DateOnly?)o.CutoverDate)
                    .FirstOrDefaultAsync(ct);
            var from = lastClosed is { } closed && billingDate <= closed ? closed.AddDays(1) : billingDate;
            closing = customer.ClosingSchedule.ClosingDateFor(from);
        }

        return new DueDateForecast(billingDate, closing, await DueDateAsync(customer, closing, ct));
    }

    /// <summary>直接売上の入力中の、入金予定日を見込む。</summary>
    /// <param name="customerId">得意先の Id（請求先を持つ得意先は、その請求先の条件で求める）。</param>
    /// <param name="salesDate">売上日。</param>
    /// <param name="billingDate">請求日（空なら売上日）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>見込み。得意先が見つからなければ null。売上日がまだなければ、日付のない見込み。</returns>
    public async Task<DueDateForecast?> ForDirectSaleAsync(int customerId, DateOnly? salesDate, DateOnly? billingDate, CancellationToken ct = default)
    {
        var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == customerId, ct);
        if (customer is null)
        {
            return null;
        }

        if (customer.SettlementType == SettlementType.Cash)
        {
            return CashSale;
        }

        return salesDate is not { } sales
            ? new DueDateForecast(null, null, null)
            : await ForBillingDateAsync(customer.BillingCustomerId ?? customer.Id, Later(billingDate, sales), ct);
    }

    /// <summary>出荷の入力中の、入金予定日を見込む。</summary>
    /// <param name="customerId">得意先の Id（請求先を持つ得意先は、その請求先の条件で求める）。</param>
    /// <param name="shipmentDate">出荷日。</param>
    /// <param name="deliveryDate">納品日。</param>
    /// <param name="issueDate">起票日（売上日基準の計上日。空なら今日）。</param>
    /// <param name="billingDate">請求日（空なら計上日）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>見込み。得意先が見つからなければ null。</returns>
    public async Task<DueDateForecast?> ForShipmentAsync(
        int customerId, DateOnly? shipmentDate, DateOnly? deliveryDate, DateOnly? issueDate, DateOnly? billingDate,
        CancellationToken ct = default)
    {
        var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == customerId, ct);
        if (customer is null)
        {
            return null;
        }

        if (customer.SettlementType == SettlementType.Cash)
        {
            return CashSale;
        }

        // 売上を計上する日の見込み。得意先自身に設定した計上基準で決まる（検収基準は検収を登録するまで決まらない）。
        var basis = customer.RevenueRecognitionBasis;
        DateOnly? planned = basis switch
        {
            RevenueRecognitionBasis.Delivery => deliveryDate ?? shipmentDate,
            RevenueRecognitionBasis.SalesDate => issueDate ?? timeProvider.Today(),
            RevenueRecognitionBasis.Acceptance => null,
            _ => shipmentDate,
        };

        // 請求日は、計上日より前にはならない（計上するときに計上日にそろえる）。
        DateOnly? billing = planned is { } p ? Later(billingDate, p) : billingDate;
        if (billing is not { } date)
        {
            return basis == RevenueRecognitionBasis.Acceptance
                ? new DueDateForecast(null, null, null, "検収基準のため、検収を登録すると決まります。")
                : new DueDateForecast(null, null, null);
        }

        var forecast = await ForBillingDateAsync(customer.BillingCustomerId ?? customer.Id, date, ct);
        return forecast is not null && basis == RevenueRecognitionBasis.Acceptance
            ? forecast with { Message = "検収が遅れると、日付が変わります。" }
            : forecast;
    }

    /// <summary>現金の得意先の見込み（請求しないので、日付はなく、説明だけ出す）。</summary>
    private static readonly DueDateForecast CashSale = new(null, null, null, "現金の得意先のため、売上と同時に入金されます（請求書は作りません）。");

    /// <summary>請求日（指定がなければ計上日）と計上日の、遅い方。</summary>
    /// <param name="billingDate">請求日の指定。</param>
    /// <param name="salesDate">計上日。</param>
    /// <returns>請求日。</returns>
    private static DateOnly Later(DateOnly? billingDate, DateOnly salesDate)
        => billingDate is { } b && b > salesDate ? b : salesDate;
}
