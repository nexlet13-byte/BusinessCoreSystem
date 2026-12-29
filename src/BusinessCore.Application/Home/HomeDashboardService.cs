using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Billing;
using BusinessCore.Application.Inventory;
using BusinessCore.Application.Purchasing;
using BusinessCore.Application.Reports;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Masters;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Home;

/// <summary>
/// ホームのダッシュボードの数字を集める。集計は、売上ダッシュボード・受注残一覧・売掛金残高一覧表・入金残一覧・在庫一覧の
/// 既存のサービスをそのまま使うので、各画面の合計と必ず一致する。権限のない項目は読まない。
/// </summary>
/// <param name="db">データベース。</param>
/// <param name="salesDashboard">売上ダッシュボード。</param>
/// <param name="backlog">受注残一覧。</param>
/// <param name="receivables">売掛金残高一覧表。</param>
/// <param name="receiptBalances">入金残一覧。</param>
/// <param name="inventory">在庫一覧。</param>
/// <param name="purchaseOrders">発注（入荷予定の集計）。</param>
/// <param name="timeProvider">今日の日付を決める時計。</param>
public sealed class HomeDashboardService(
    IAppDbContext db, SalesDashboardService salesDashboard, OrderBacklogService backlog, ReceivableBalanceService receivables,
    ReceiptBalanceListService receiptBalances, InventoryService inventory, PurchaseOrderService purchaseOrders, TimeProvider timeProvider)
{
    /// <summary>要対応リストに出す受注残の明細の数。</summary>
    public const int OverdueLineCount = 5;

    /// <summary>ダッシュボードの内容を作る。</summary>
    /// <param name="scope">出す項目。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>ダッシュボード。</returns>
    public async Task<HomeDashboardModel> BuildAsync(HomeDashboardScope scope, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var today = timeProvider.Today();
        return new HomeDashboardModel(
            today,
            scope.Sales ? await SalesAsync(today, ct) : null,
            scope.Orders ? await BacklogAsync(ct) : null,
            scope.Invoices ? await ReceivableAsync(today, ct) : null,
            scope.Receipts ? await UnmatchedAsync(ct) : null,
            scope.Inventory ? (await inventory.SearchAsync(new InventorySearch(), ct)).TotalAmount : null,
            scope.Closing ? await ClosingTodayCountAsync(today, ct) : null,
            scope.ReceiptSchedule ? await ReceiptScheduleAsync(today, ct) : null);
    }

    /// <summary>本日の入荷予定の明細数と、納期を過ぎた明細数を数える（入荷予定の一覧と同じ条件）。</summary>
    /// <param name="today">今日。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>入荷予定。</returns>
    private async Task<HomeReceiptScheduleCard> ReceiptScheduleAsync(DateOnly today, CancellationToken ct)
    {
        var due = await purchaseOrders.ScheduleAsync(new ReceiptScheduleSearch(From: today, To: today), ct);
        var overdue = await purchaseOrders.ScheduleAsync(new ReceiptScheduleSearch(To: today.AddDays(-1)), ct);
        return new HomeReceiptScheduleCard(due.TotalCount, overdue.TotalCount);
    }

    /// <summary>今月の売上と12か月の推移を作る。</summary>
    /// <param name="today">今日。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>売上。</returns>
    private async Task<HomeSalesCard> SalesAsync(DateOnly today, CancellationToken ct)
    {
        var model = await salesDashboard.BuildAsync(SalesDashboardService.DefaultFrom(today), today, ct);
        var current = model.Months[^1];
        return new HomeSalesCard(current.Month, current.Amount, current.PreviousAmount, current.Percent, model.Months);
    }

    /// <summary>受注残と、納期を過ぎた明細を作る。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>受注残。</returns>
    private async Task<HomeBacklogCard> BacklogAsync(CancellationToken ct)
    {
        var all = await backlog.BuildAsync(new OrderBacklogQuery(null, null), ct);
        var overdue = await backlog.BuildAsync(new OrderBacklogQuery(null, null, OrderBacklogSort.Delivery, OverdueOnly: true), ct);
        var lines = overdue.Entries.Where(e => e.Line is not null).Select(e => e.Line!).Take(OverdueLineCount).ToList();
        return new HomeBacklogCard(all.Total.Count, all.Total.Amount, all.Total.InclusiveAmount, overdue.Total.Count, lines);
    }

    /// <summary>売掛金の残高と、入金期限を過ぎた金額を作る。</summary>
    /// <param name="today">今日。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>売掛金。</returns>
    private async Task<HomeReceivableCard> ReceivableAsync(DateOnly today, CancellationToken ct)
    {
        var month = new DateOnly(today.Year, today.Month, 1);
        var balance = await receivables.BuildAsync(new ReceivableBalanceQuery(month), ct);
        var overdue = await receiptBalances.BuildAsync(new ReceiptBalanceQuery(today, OutstandingOnly: true, OverdueOnly: true), ct);
        return new HomeReceivableCard(balance.Total.Balance, overdue.Total.Remaining, overdue.Rows.Count());
    }

    /// <summary>未確定の未消込の入金の件数と金額を数える。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>未消込の入金。</returns>
    private async Task<HomeUnmatchedCard> UnmatchedAsync(CancellationToken ct)
    {
        var pending = db.UnmatchedReceipts.AsNoTracking().Where(u => u.Status == UnmatchedReceiptStatus.Pending);
        var count = await pending.CountAsync(ct);
        var amount = await pending.SumAsync(u => (decimal?)u.Amount, ct) ?? 0;
        return new HomeUnmatchedCard(count, amount);
    }

    /// <summary>
    /// 今日が締日の得意先（請求先になる掛けの得意先で、都度締めでないもの）の数を数える。
    /// 締められるかどうか（売上や入金があるか）までは調べない（請求締めの確認は、得意先ごとに問い合わせるので、得意先が増えるとホームが遅くなる）。
    /// </summary>
    /// <param name="today">今日。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>得意先の数。</returns>
    private async Task<int> ClosingTodayCountAsync(DateOnly today, CancellationToken ct)
    {
        var customers = await db.Customers.AsNoTracking()
            .Where(c => c.IsActive && c.SettlementType == SettlementType.Credit && c.BillingCustomerId == null && c.ClosingType != ClosingType.PerTransaction)
            .ToListAsync(ct);
        return customers.Count(c => c.ClosingSchedule.ClosingDateFor(today) == today);
    }
}
