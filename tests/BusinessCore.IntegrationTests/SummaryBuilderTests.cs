using System.Text;
using BusinessCore.Application.Common;
using BusinessCore.Application.Reports;
using BusinessCore.Domain.Common;

namespace BusinessCore.IntegrationTests;

/// <summary>売上集計と入金集計に共通する部品（条件の確認・前年同期の重ね合わせ・軸での分け方・CSV）の確認。</summary>
public class SummaryBuilderTests
{
    [Fact]
    public void 条件の誤りは日付の呼び名つきのメッセージになる()
    {
        var ex = Assert.Throws<DomainException>(() => SummaryBuilder.Validate("入金日", new(2026, 12, 2), new(2026, 12, 1), ReceiptSummaryAxis.Day, null, false));
        Assert.Contains("入金日の開始", ex.Message, StringComparison.Ordinal);

        Assert.Throws<DomainException>(() => SummaryBuilder.Validate("売上日", new(2026, 1, 1), new(2026, 12, 1), SalesSummaryAxis.Day, SalesSummaryAxis.Day, false));
        Assert.Throws<DomainException>(() => SummaryBuilder.Validate("売上日", new(2026, 1, 1), new(2026, 12, 1), (SalesSummaryAxis)99, null, false));
        Assert.Throws<DomainException>(() => SummaryBuilder.Validate("売上日", new(1, 1, 1), new(1, 12, 1), SalesSummaryAxis.Day, null, true));
        SummaryBuilder.Validate("売上日", new(2026, 1, 1), new(2026, 12, 1), SalesSummaryAxis.Day, SalesSummaryAxis.Month, true);
    }

    [Fact]
    public async Task 前年同期は1年進めて今の期間に重ね範囲の外は捨てる()
    {
        var period = new ReportPeriod(new(2028, 2, 29), new(2028, 3, 31));
        var before = period.YearsEarlier(SummaryBuilder.PreviousYears);
        var loaded = await SummaryBuilder.LoadPreviousAsync(
            period,
            before,
            _ => Task.FromResult(new List<TestFact> { new(new(2027, 2, 28), 100m), new(new(2027, 3, 1), 200m) }),
            (f, date) => f with { FactDate = date, IsPrevious = true });

        // 2027/02/28 は 2028/02/28 になり、期間（2028/02/29〜）の外なので捨てる。
        var kept = Assert.Single(loaded);
        Assert.Equal(new DateOnly(2028, 3, 1), kept.FactDate);
        Assert.True(kept.IsPrevious);
    }

    [Fact]
    public void 軸で分けて2段目と前年同期を合計する()
    {
        List<TestFact> now = [new(new(2026, 12, 1), 100m), new(new(2026, 12, 1), 50m), new(new(2026, 12, 2), 10m)];
        List<TestFact> before = [new(new(2026, 12, 1), 70m, true), new(new(2026, 12, 3), 5m, true)];

        var groups = SummaryBuilder.Group(
            now, before, true, true,
            (level, f) => level == 0 ? SummaryBuilder.Month(f.FactDate) : SummaryBuilder.Day(f.FactDate),
            list => list.Sum(f => f.Amount), a => a);

        var december = Assert.Single(groups);
        Assert.Equal("2026/12", december.Label);
        Assert.Equal(160m, december.Amount);
        Assert.Equal(75m, december.PreviousAmount);
        Assert.Equal(["2026/12/01", "2026/12/02", "2026/12/03"], december.Rows.Select(r => r.Label));
        Assert.Equal([150m, 10m, 0m], december.Rows.Select(r => r.Amount));
        Assert.Equal([70m, 0m, 5m], december.Rows.Select(r => r.PreviousAmount ?? -1m));
    }

    [Fact]
    public void CSVは1段目と2段目を別の列にして前年同期の列を足す()
    {
        var groups = new List<SummaryGroup<decimal>>
        {
            new("A", 150m, 150m, [new SummaryRow<decimal>("x", 150m, 150m, 100m)], 100m),
        };

        var bytes = SummaryBuilder.ToCsv("軸1", "軸2", ["金額"], true, groups, a => [Csv.Number(a)]);
        var lines = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal("軸1,軸2,金額,前年同期,増減,前年比（%）", lines[0]);
        Assert.Equal("A,x,150,100,50,150", lines[1]);
    }

    /// <summary>テスト用の元データ。</summary>
    /// <param name="FactDate">日付。</param>
    /// <param name="Amount">金額。</param>
    /// <param name="IsPrevious">前年同期か。</param>
    private sealed record TestFact(DateOnly FactDate, decimal Amount, bool IsPrevious = false) : ISummaryFact;
}
