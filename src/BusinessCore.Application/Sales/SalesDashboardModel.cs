namespace BusinessCore.Application.Sales;

/// <summary>ダッシュボードの合計。</summary>
/// <param name="Amount">売上（税抜）。</param>
/// <param name="PreviousAmount">前年同期の売上（税抜）。</param>
/// <param name="Percent">前年比（%。小数第1位に丸め済み。売上集計の画面と同じ丸め）。前年同期が0以下なら null。</param>
/// <param name="Count">伝票数（赤伝は引く）。</param>
public sealed record SalesDashboardTotal(decimal Amount, decimal? PreviousAmount, decimal? Percent, int Count);

/// <summary>ダッシュボードの月ごとの売上。</summary>
/// <param name="Month">月（yyyy-MM）。</param>
/// <param name="Amount">売上（税抜）。</param>
/// <param name="PreviousAmount">前年同月の売上（税抜）。</param>
/// <param name="Percent">前年同月比（%。小数第1位に丸め済み）。前年同月が0以下なら null。</param>
/// <param name="Count">伝票数（赤伝は引く）。</param>
public sealed record SalesDashboardMonth(string Month, decimal Amount, decimal? PreviousAmount, decimal? Percent, int Count);

/// <summary>ダッシュボードの順位表の1行（得意先別・商品別）。</summary>
/// <param name="Label">「コード 名称」の表示。</param>
/// <param name="Amount">売上（税抜）。</param>
/// <param name="Share">構成比（0〜1。売上がプラスの行の合計に対する割合。売上が0以下の行は0）。</param>
public sealed record SalesDashboardRank(string Label, decimal Amount, decimal Share);

/// <summary>売上ダッシュボード（ブラウザの TypeScript が読む JSON の元）。</summary>
/// <param name="From">売上日の開始。</param>
/// <param name="To">売上日の終了。</param>
/// <param name="Total">合計。</param>
/// <param name="Months">月ごとの売上（売上のない月も 0 で入れる）。</param>
/// <param name="TopCustomers">得意先別の上位（売上の大きい順）。</param>
/// <param name="TopProducts">商品別の上位（売上の大きい順）。</param>
public sealed record SalesDashboardModel(
    DateOnly From, DateOnly To, SalesDashboardTotal Total, IReadOnlyList<SalesDashboardMonth> Months,
    IReadOnlyList<SalesDashboardRank> TopCustomers, IReadOnlyList<SalesDashboardRank> TopProducts);
