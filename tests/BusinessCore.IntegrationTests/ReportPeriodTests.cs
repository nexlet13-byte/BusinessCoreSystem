using BusinessCore.Application.Reports;

namespace BusinessCore.IntegrationTests;

/// <summary>帳票の期間（前年同期など、年単位でずらす）の確認。</summary>
public class ReportPeriodTests
{
    [Theory]
    [InlineData("2026-12-01", "2026-12-21", "2025-12-01", "2025-12-21")]
    [InlineData("2026-01-01", "2026-12-31", "2025-01-01", "2025-12-31")]
    [InlineData("2026-12-15", "2027-01-14", "2025-12-15", "2026-01-14")]
    [InlineData("2028-02-01", "2028-02-29", "2027-02-01", "2027-02-28")]
    [InlineData("2028-02-01", "2028-02-28", "2027-02-01", "2027-02-28")]
    public void 前年同期は1年前の同じ月日になる(string from, string to, string expectedFrom, string expectedTo)
    {
        var earlier = new ReportPeriod(DateOnly.Parse(from), DateOnly.Parse(to)).YearsEarlier(1);

        Assert.Equal(new ReportPeriod(DateOnly.Parse(expectedFrom), DateOnly.Parse(expectedTo)), earlier);
    }

    [Fact]
    public void 終了日が月末なら前年同期の終了日も月末になる()
    {
        // 2025年2月は28日が月末だが、前年（2024年）の2月は29日が月末。
        var earlier = new ReportPeriod(new(2025, 2, 1), new(2025, 2, 28)).YearsEarlier(1);

        Assert.Equal(new DateOnly(2024, 2, 29), earlier.To);

        // 月末でない日は、同じ月日（2025/02/27 の前年同期は 2024/02/27）。
        Assert.Equal(new DateOnly(2024, 2, 27), new ReportPeriod(new(2025, 2, 1), new(2025, 2, 27)).YearsEarlier(1).To);
    }

    [Theory]
    [InlineData("2025-12-18", "2026-12-18")]
    [InlineData("2028-02-29", "2029-02-28")]
    [InlineData("2028-02-28", "2029-02-28")]
    [InlineData("2027-12-31", "2028-12-31")]
    public void 前の期間の日付を1年進めて今の期間に重ねる(string previous, string expected)
        => Assert.Equal(DateOnly.Parse(expected), ReportPeriod.Align(DateOnly.Parse(previous), 1));
}
