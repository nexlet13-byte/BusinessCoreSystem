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

    /// <summary>指定できる期間の長さ（月）。</summary>
    public const int MaxMonths = 60;

    /// <summary>ダッシュボードの内容を作る。</summary>
    /// <param name="from">売上日の開始。</param>
    /// <param name="to">売上日の終了。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>ダッシュボード。</returns>
    /// <exception cref="DomainException">期間が正しくないとき（開始が終了より後、5年を超える、前年同期を比べられない）。</exception>
    public async Task<SalesDashboardModel> BuildAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        if (from > to)
        {
            throw new DomainException("売上日の開始は、終了以前の日付にしてください。");
        }

        if (MonthsBetween(from, to) > MaxMonths)
        {
            throw new DomainException($"期間は{MaxMonths / 12}年以内にしてください。");
        }

        var monthly = await summary.BuildAsync(new SalesSummaryQuery(from, to, SalesSummaryAxis.Month, Compare: true), ct);
        var customers = await summary.BuildAsync(new SalesSummaryQuery(from, to, SalesSummaryAxis.Customer), ct);
        var products = await summary.BuildAsync(new SalesSummaryQuery(from, to, SalesSummaryAxis.Product), ct);

        return new SalesDashboardModel(
            from, to,
            new SalesDashboardTotal(monthly.Total.Amount, monthly.PreviousAmount, monthly.Ratio, monthly.Total.Count),
            Months(monthly, from, to),
            Top(customers),
            Top(products));
    }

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
        for (var month = new DateOnly(from.Year, from.Month, 1); month <= to; month = month.AddMonths(1))
        {
            var label = month.ToString("yyyy/MM", CultureInfo.InvariantCulture);
            months.Add(byLabel.TryGetValue(label, out var group)
                ? new SalesDashboardMonth(
                    month.ToString("yyyy-MM", CultureInfo.InvariantCulture), group.Amounts.Amount, group.PreviousAmount, group.Amounts.Count)
                : new SalesDashboardMonth(month.ToString("yyyy-MM", CultureInfo.InvariantCulture), 0, 0, 0));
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
