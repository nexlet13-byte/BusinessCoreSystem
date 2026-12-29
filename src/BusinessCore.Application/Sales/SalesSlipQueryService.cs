using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Billing;
using BusinessCore.Application.Accounting;
using BusinessCore.Application.Common;
using BusinessCore.Application.Lookup;
using BusinessCore.Application.Reports;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Sales;

/// <summary>
/// 出荷・売上伝票の一覧・詳細の照会。データは変更しない。
/// </summary>
/// <param name="db">データベース。</param>
/// <param name="timeProvider">現在時刻の提供元。</param>
/// <param name="journals">仕訳の照会。</param>
/// <param name="dueEstimator">入金予定日の見込み。</param>
public sealed class SalesSlipQueryService(
    IAppDbContext db, TimeProvider timeProvider, JournalService journals, PaymentDueEstimator dueEstimator)
{
    /// <summary>出荷・売上伝票を検索する。</summary>
    /// <param name="search">検索条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧の1ページ分。</returns>
    public Task<PagedResult<SalesSlipListItem>> SearchAsync(SalesSlipSearch search, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(search);

        // 直接売上には受注がないので、受注は外部結合にする。
        var query =
            from s in db.SalesSlips.AsNoTracking()
            join o in db.SalesOrders on s.SalesOrderId equals (int?)o.Id into orders
            from o in orders.DefaultIfEmpty()
            join c in db.Customers on s.CustomerId equals c.Id
            select new { Slip = s, Order = o, Customer = c };

        var slipNumber = DocumentNumbers.Upgrade(MasterLookupService.NormalizeCode(search.SlipNumber));
        if (slipNumber.Length > 0)
        {
            query = query.Where(x => x.Slip.SlipNumber.Contains(slipNumber));
        }

        var orderNumber = DocumentNumbers.Upgrade(MasterLookupService.NormalizeCode(search.OrderNumber));
        if (orderNumber.Length > 0)
        {
            query = query.Where(x => x.Order != null && x.Order.OrderNumber.Contains(orderNumber));
        }

        var customerCode = MasterLookupService.NormalizeCode(search.CustomerCode);
        if (customerCode.Length > 0)
        {
            query = query.Where(x => x.Customer.Code == customerCode);
        }

        if (search.Status is { } status)
        {
            query = query.Where(x => x.Slip.Status == status);
        }

        if (search.From is { } from)
        {
            query = query.Where(x => x.Slip.ShipmentDate >= from);
        }

        if (search.To is { } to)
        {
            query = query.Where(x => x.Slip.ShipmentDate <= to);
        }

        return query
            .OrderByDescending(x => x.Slip.SlipNumber)
            .Select(x => new SalesSlipListItem(
                x.Slip.Id, x.Slip.SlipNumber, x.Order == null ? null : x.Order.OrderNumber, x.Slip.ShipmentDate, x.Slip.SalesDate,
                x.Customer.Name,
                x.Slip.AmountExcludingTax, x.Slip.TaxAmount, x.Slip.Status, x.Slip.ReversalOfId != null))
            .ToPagedResultAsync(search.Page, cancellationToken: ct);
    }

    /// <summary>一覧を開いたときの検索条件。出荷日は1ヵ月前から当日まで。</summary>
    /// <returns> 検索条件。</returns>
    public SalesSlipSearch DefaultSearch()
    {
        var today = timeProvider.Today();
        return new SalesSlipSearch(From: today.AddMonths(-1), To: today);
    }

    /// <summary>受注番号から受注の Id を返す。</summary>
    /// <param name="orderNumber">受注番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>受注の Id。</returns>
    public async Task<int> FindOrderIdAsync(string orderNumber, CancellationToken ct = default)
    {
        var number = DocumentNumbers.Upgrade(MasterLookupService.NormalizeCode(orderNumber));
        return await db.SalesOrders.Where(o => o.OrderNumber == number).Select(o => (int?)o.Id).FirstOrDefaultAsync(ct)
            ?? throw new DomainException($"受注番号「{number}」はありません。");
    }

    /// <summary>伝票の詳細を返す。</summary>
    /// <param name="id">伝票の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>詳細。</returns>
    public async Task<SalesSlipDetail> GetDetailAsync(int id, CancellationToken ct = default)
    {
        var slip = await SalesPosting.FindAsync(db.SalesSlips.AsNoTracking(), id, ct);
        var orderNumber = await db.SalesOrders.Where(o => o.Id == slip.SalesOrderId).Select(o => o.OrderNumber).FirstOrDefaultAsync(ct);
        var customer = await db.Customers.AsNoTracking().SingleAsync(c => c.Id == slip.CustomerId, ct);
        var billingName = await db.Customers.Where(c => c.Id == slip.BillingCustomerId).Select(c => c.Name).SingleAsync(ct);
        var staffName = await db.Employees.Where(e => e.Id == slip.StaffEmployeeId).Select(e => e.Name).FirstOrDefaultAsync(ct);
        var departmentName = await db.Departments.Where(d => d.Id == slip.DepartmentId).Select(d => d.Name).FirstOrDefaultAsync(ct);
        var productIds = slip.Lines.Select(l => l.ProductId).OfType<int>().ToList();
        var codes = await db.Products.Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Code, ct);

        var reversalOf = await ReferenceAsync(s => s.Id == slip.ReversalOfId, ct);
        var reversedBy = await ReferenceAsync(s => s.ReversalOfId == slip.Id, ct);
        var journal = slip.JournalEntry is null ? null : (await journals.ToViewsAsync([slip.JournalEntry], ct))[0];
        var costJournal = slip.CostJournalEntry is null ? null : (await journals.ToViewsAsync([slip.CostJournalEntry], ct))[0];
        var warehouseName = await db.Warehouses.Where(w => w.Id == slip.WarehouseId).Select(w => w.Code + " " + w.Name).FirstOrDefaultAsync(ct);
        var correctionOf = await ReferenceAsync(s => s.Id == slip.CorrectionOfId, ct);
        var correctedBy = await ReferenceAsync(s => s.CorrectionOfId == slip.Id, ct);

        // 入金予定日：請求書を発行済みなら確定した日付、未請求の計上済みなら見込み（赤伝・取消済み・未計上は出さない）。
        DateOnly? dueDate = null;
        var confirmed = false;
        string? invoiceNumber = null;
        string? dueNote = null;
        if (slip.InvoiceId is { } invoiceId)
        {
            var invoice = await db.Invoices.AsNoTracking().Where(i => i.Id == invoiceId).Select(i => new { i.InvoiceNumber, i.DueDate }).FirstOrDefaultAsync(ct);
            (dueDate, confirmed, invoiceNumber) = (invoice?.DueDate, invoice is not null, invoice?.InvoiceNumber);
        }
        else if (slip.Status == SalesSlipStatus.AwaitingAcceptance)
        {
            dueNote = "検収を登録して売上を計上すると決まります。";
        }
        else if (slip.IsCashSale)
        {
            dueNote = slip.AmountIncludingTax < 0
                ? "現金売りです（返品の分を、売上と同時に現金で払い戻しています）。"
                : "現金売りです（売上と同時に入金しています）。";
        }
        else if (slip is { Status: SalesSlipStatus.Posted, IsReversal: false, BillingDate: { } billingDate })
        {
            dueDate = (await dueEstimator.ForBillingDateAsync(slip.BillingCustomerId, billingDate, ct))?.DueDate;
        }

        return new SalesSlipDetail(
            slip, slip.SalesOrderId, orderNumber, customer.Code, customer.Name, billingName, staffName, departmentName,
            codes, reversalOf, reversedBy, journal, Convert.ToBase64String(slip.RowVersion))
        {
            CorrectionOf = correctionOf,
            CorrectedBy = correctedBy,
            DueDate = dueDate,
            DueDateIsConfirmed = confirmed,
            InvoiceNumber = invoiceNumber,
            DueDateNote = dueNote,
            WarehouseName = warehouseName,
            CostJournal = costJournal,
        };
    }

    /// <summary>受注の画面に出す、その受注の出荷・売上伝票。</summary>
    /// <param name="orderId">受注の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>伝票の一覧。</returns>
    public async Task<IReadOnlyList<SalesSlipListItem>> ListByOrderAsync(int orderId, CancellationToken ct = default)
        => await (
            from s in db.SalesSlips.AsNoTracking()
            join o in db.SalesOrders on s.SalesOrderId equals o.Id
            join c in db.Customers on s.CustomerId equals c.Id
            where s.SalesOrderId == orderId
            orderby s.SlipNumber
            select new SalesSlipListItem(
                s.Id, s.SlipNumber, o.OrderNumber, s.ShipmentDate, s.SalesDate, c.Name,
                s.AmountExcludingTax, s.TaxAmount, s.Status, s.ReversalOfId != null))
            .ToListAsync(ct);

    /// <summary>条件に一致する伝票への参照を返す。</summary>
    /// <param name="predicate">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>参照（なければ null）。</returns>
    private Task<SlipReference?> ReferenceAsync(System.Linq.Expressions.Expression<Func<SalesSlip, bool>> predicate, CancellationToken ct)
        => db.SalesSlips.AsNoTracking().Where(predicate)
            .Select(s => new SlipReference(s.Id, s.SlipNumber))
            .FirstOrDefaultAsync(ct);
}
