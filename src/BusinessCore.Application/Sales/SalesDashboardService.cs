using System.Globalization;
using BusinessCore.Application.Reports;
using BusinessCore.Domain.Common;

namespace BusinessCore.Application.Sales;

/// <summary>
/// 売上ダッシュボードの内容を作る。集計は売上集計（<see cref="SalesSummaryService"/>）をそのまま使うので、
/// 金額と伝票数は「売上集計」の画面と必ず一致する。
/// </summary>
/// <param name="summary">売上集計。</param>
public sealed class SalesDashboardService(SalesSummaryService summary)
{
    /// <summary>順位表に出す件数。</summary>
    public const int TopCount = 10;

    /// <summary>指定できる期間の長さ（開始の月と終了の月を含む月数）。</summary>
    public const int MaxMonths = 60;

    /// <summary>指定できる最も古い年（前年同期や月の計算が日付の範囲を超えないようにする）。</summary>
    public const int MinYear = 1900;

    /// <summary>指定できる最も新しい年。</summary>
    public const int MaxYear = 2999;

    /// <summary>ダッシュボードの内容を作る。</summary>
    /// <param name="from">売上日の開始。</param>
    /// <param name="to">売上日の終了。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>ダッシュボード。</returns>
    /// <exception cref="DomainException">期間が正しくないとき（開始が終了より後、60か月を超える、年が範囲外）。</exception>
    public async Task<SalesDashboardModel> BuildAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        if (from > to)
        {
            throw new DomainException("売上日の開始は、終了以前の日付にしてください。");
        }

        if (from.Year < MinYear || to.Year > MaxYear)
        {
            throw new DomainException($"売上日は{MinYear}年から{MaxYear}年の間で指定してください。");
        }

        if (MonthsBetween(from, to) > MaxMonths)
        {
            throw new DomainException($"期間は{MaxMonths}か月（開始の月と終了の月を含む）以内にしてください。");
        }

        // 3つの集計は、売上の元データを1回ずつ読んで作る（別々に作ると、同じデータを何度も読む）。
        var models = await summary.BuildManyAsync(
            [
                new SalesSummaryQuery(from, to, SalesSummaryAxis.Month, Compare: true),
                new SalesSummaryQuery(from, to, SalesSummaryAxis.Customer),
                new SalesSummaryQuery(from, to, SalesSummaryAxis.Product),
            ],
            ct);
        var (monthly, customers, products) = (models[0], models[1], models[2]);

        return new SalesDashboardModel(
            from, to,
            new SalesDashboardTotal(
                monthly.Total.Amount, monthly.PreviousAmount, SalesSummaryComparison.Percent(monthly.Ratio), monthly.Total.Count),
            Months(monthly, from, to),
            Top(customers),
            Top(products));
    }

    /// <summary>期間を指定しないときの開始日（終了日の月の月初から11か月前＝終了の月を含めて12か月）。</summary>
    /// <param name="end">終了日。</param>
    /// <returns>開始日。終了日の年が範囲外なら、そのまま終了日を返す（BuildAsync が範囲外として断る）。</returns>
    public static DateOnly DefaultFrom(DateOnly end)
        => end.Year <= MinYear ? end : new DateOnly(end.Year, end.Month, 1).AddMonths(-11);

    /// <summary>期間に入る月の数（開始の月と終了の月を含む）。</summary>
    /// <param name="from">開始日。</param>
    /// <param name="to">終了日。</param>
    /// <returns>月の数。</returns>
    internal static int MonthsBetween(DateOnly from, DateOnly to) => ((to.Year - from.Year) * 12) + to.Month - from.Month + 1;

    /// <summary>期間の月を並べる。売上のない月は 0 で入れる（グラフが途切れないように）。</summary>
    /// <param name="monthly">月を軸にした売上集計（前年同期つき）。</param>
    /// <param name="from">期間の開始日。</param>
    /// <param name="to">期間の終了日。</param>
    /// <returns>期間の月ごとの売上。</returns>
    private static List<SalesDashboardMonth> Months(SalesSummaryModel monthly, DateOnly from, DateOnly to)
    {
        var byLabel = monthly.Groups.ToDictionary(g => g.Label);
        var months = new List<SalesDashboardMonth>();
        var first = new DateOnly(from.Year, from.Month, 1);
        for (var i = 0; i < MonthsBetween(from, to); i++)
        {
            var month = first.AddMonths(i);
            var label = month.ToString("yyyy/MM", CultureInfo.InvariantCulture);
            months.Add(byLabel.TryGetValue(label, out var group)
                ? new SalesDashboardMonth(
                    month.ToString("yyyy-MM", CultureInfo.InvariantCulture), group.Amounts.Amount, group.PreviousAmount,
                    SalesSummaryComparison.Percent(group.Ratio), group.Amounts.Count)
                : new SalesDashboardMonth(month.ToString("yyyy-MM", CultureInfo.InvariantCulture), 0, 0, null, 0));
        }

        return months;
    }

    /// <summary>売上の大きい順に上位を取り、構成比（売上がプラスの行の合計に対する割合）を付ける。</summary>
    /// <param name="model">得意先または商品を軸にした売上集計。</param>
    /// <returns>上位の行。</returns>
    private static List<SalesDashboardRank> Top(SalesSummaryModel model)
    {
        var positive = model.Groups.Where(g => g.Amounts.Amount > 0).Sum(g => g.Amounts.Amount);
        return model.Groups
            .OrderByDescending(g => g.Amounts.Amount).ThenBy(g => g.Label, StringComparer.Ordinal)
            .Take(TopCount)
            .Select(g => new SalesDashboardRank(g.Label, g.Amounts.Amount, g.Amounts.Amount > 0 ? g.Amounts.Amount / positive : 0))
            .ToList();
    }
}
