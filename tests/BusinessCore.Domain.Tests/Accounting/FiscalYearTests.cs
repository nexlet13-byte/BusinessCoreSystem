using BusinessCore.Domain.Accounting;

namespace BusinessCore.Domain.Tests.Accounting;

public class FiscalYearTests
{
    [Theory]
    [InlineData(3, 4)]
    [InlineData(12, 1)]
    [InlineData(8, 9)]
    public void 期首月は決算月の翌月(int closingMonth, int expected)
        => Assert.Equal(expected, FiscalYear.StartMonthOf(closingMonth));

    [Theory]
    [InlineData("2027-03-31", 3, "2026-04-01", "2027-03-31")] // 期末日は当期
    [InlineData("2027-04-01", 3, "2027-04-01", "2028-03-31")] // 翌日から翌期
    [InlineData("2027-06-15", 12, "2027-01-01", "2027-12-31")]
    [InlineData("2027-12-01", 2, "2027-03-01", "2028-02-29")] // 2月決算のうるう年
    public void 指定日が属する会計年度(string date, int closingMonth, string start, string end)
    {
        var year = FiscalYear.Containing(DateOnly.Parse(date), closingMonth);

        Assert.Equal(DateOnly.Parse(start), year.Start);
        Assert.Equal(DateOnly.Parse(end), year.End);
    }

    [Theory]
    [InlineData("2026-03-31", false)] // 前の会計年度の期末日
    [InlineData("2026-04-01", true)] // 期首日
    [InlineData("2027-03-31", true)] // 期末日
    [InlineData("2027-04-01", false)] // 次の会計年度の期首日
    public void 会計年度に入る日かを返す(string date, bool expected)
        => Assert.Equal(expected, FiscalYear.Containing(new DateOnly(2026, 12, 1), 3).Contains(DateOnly.Parse(date)));

    [Theory]
    [InlineData(0)]
    [InlineData(13)]
    public void 決算月は1から12(int month)
        => Assert.Throws<ArgumentOutOfRangeException>(() => FiscalYear.StartMonthOf(month));
}
