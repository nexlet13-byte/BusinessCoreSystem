using BusinessCore.Application.Reports;
using BusinessCore.Application.Sales;

namespace BusinessCore.Application.Home;

/// <summary>ホームのダッシュボードに出す項目（ログイン中のユーザーが見られるものだけを true にする）。</summary>
/// <param name="Sales">売上（今月の売上と推移）。</param>
/// <param name="Orders">受注残。</param>
/// <param name="Invoices">売掛金・入金期限超過（請求の照会権限）。</param>
/// <param name="Closing">今日が締日の得意先（請求の更新権限）。</param>
/// <param name="Receipts">未消込の入金。</param>
/// <param name="Inventory">在庫評価額。</param>
/// <param name="ReceiptSchedule">本日の入荷予定（発注の照会権限）。</param>
public sealed record HomeDashboardScope(
    bool Sales, bool Orders, bool Invoices, bool Closing, bool Receipts, bool Inventory, bool ReceiptSchedule = false);

/// <summary>今月の売上と、12か月の推移。</summary>
/// <param name="Month">今月（yyyy-MM）。</param>
/// <param name="Amount">今月の売上（税抜）。</param>
/// <param name="PreviousAmount">前年同月の売上（税抜）。</param>
/// <param name="Percent">前年同月比（%）。前年同月が0以下なら null。</param>
/// <param name="Months">今月までの12か月の売上（売上のない月は0）。</param>
public sealed record HomeSalesCard(string Month, decimal Amount, decimal? PreviousAmount, decimal? Percent, IReadOnlyList<SalesDashboardMonth> Months);

/// <summary>受注残。</summary>
/// <param name="Count">受注残のある明細の数。</param>
/// <param name="Amount">受注残の金額（税抜の行の合計。内税の行は <paramref name="InclusiveAmount"/> に分ける）。</param>
/// <param name="InclusiveAmount">単価が税込（内税）の行の受注残の金額（税込）。</param>
/// <param name="OverdueCount">希望納期を過ぎた明細の数。</param>
/// <param name="OverdueLines">希望納期を過ぎた明細（納期の古い順に上位だけ）。</param>
public sealed record HomeBacklogCard(
    int Count, decimal Amount, decimal InclusiveAmount, int OverdueCount, IReadOnlyList<OrderBacklogLine> OverdueLines);

/// <summary>売掛金。</summary>
/// <param name="Balance">今月末の売掛金残高（売掛金残高一覧表の合計と同じ）。</param>
/// <param name="OverdueAmount">入金予定日を過ぎても入金されていない金額（入金残一覧の期限超過の合計）。</param>
/// <param name="OverdueCustomers">期限を過ぎた請求先の数。</param>
public sealed record HomeReceivableCard(decimal Balance, decimal OverdueAmount, int OverdueCustomers);

/// <summary>未消込の入金（人が確かめる前のもの）。</summary>
/// <param name="Count">件数。</param>
/// <param name="Amount">金額の合計。</param>
public sealed record HomeUnmatchedCard(int Count, decimal Amount);

/// <summary>本日の入荷予定（発注残のある明細）。</summary>
/// <param name="TodayCount">納期が今日の明細の数。</param>
/// <param name="OverdueCount">納期を過ぎても入荷していない明細の数。</param>
public sealed record HomeReceiptScheduleCard(int TodayCount, int OverdueCount);

/// <summary>
/// ホームのダッシュボード。権限のない項目は null（画面に出さない）。
/// </summary>
/// <param name="Today">今日（日本時間）。</param>
/// <param name="Sales">今月の売上。</param>
/// <param name="Backlog">受注残。</param>
/// <param name="Receivable">売掛金。</param>
/// <param name="Unmatched">未消込の入金。</param>
/// <param name="StockAmount">在庫評価額の合計。</param>
/// <param name="ClosingTodayCount">今日が締日の得意先の数（締められるかどうかは調べない）。</param>
/// <param name="ReceiptSchedule">本日の入荷予定。</param>
public sealed record HomeDashboardModel(
    DateOnly Today, HomeSalesCard? Sales, HomeBacklogCard? Backlog, HomeReceivableCard? Receivable, HomeUnmatchedCard? Unmatched,
    decimal? StockAmount, int? ClosingTodayCount, HomeReceiptScheduleCard? ReceiptSchedule = null);
