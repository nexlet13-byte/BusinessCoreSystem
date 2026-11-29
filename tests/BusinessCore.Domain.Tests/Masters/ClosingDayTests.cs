using BusinessCore.Domain.Masters;

namespace BusinessCore.Domain.Tests.Masters;

public class ClosingDayTests
{
    private static readonly ClosingDay Day20 = new(20);

    [Theory]
    [InlineData("2027-01-20", "2027-01-20")] // 締日当日は当月の締めに入る
    [InlineData("2027-01-21", "2027-02-20")] // 翌日からは翌月の締め
    [InlineData("2026-12-25", "2027-01-20")] // 年をまたぐ
    public void 二十日締めの取引日と締日(string transactionDate, string expected)
    {
        Assert.Equal(DateOnly.Parse(expected), Day20.ClosingDateFor(DateOnly.Parse(transactionDate)));
    }

    [Theory]
    [InlineData("2027-02-15", "2027-02-28")]
    [InlineData("2028-02-15", "2028-02-29")] // うるう年
    [InlineData("2027-04-30", "2027-04-30")]
    public void 末日締めは月の日数に合わせる(string transactionDate, string expected)
    {
        Assert.Equal(DateOnly.Parse(expected), ClosingDay.EndOfMonth.ClosingDateFor(DateOnly.Parse(transactionDate)));
    }

    [Fact]
    public void 締め期間は前回締日の翌日から今回締日まで()
    {
        var (from, to) = Day20.PeriodEndingOn(new DateOnly(2027, 3, 20));

        Assert.Equal(new DateOnly(2027, 2, 21), from);
        Assert.Equal(new DateOnly(2027, 3, 20), to);
    }

    [Fact]
    public void 末日締めの締め期間は月初から月末()
    {
        var (from, to) = ClosingDay.EndOfMonth.PeriodEndingOn(new DateOnly(2027, 3, 31));

        Assert.Equal(new DateOnly(2027, 3, 1), from);
        Assert.Equal(new DateOnly(2027, 3, 31), to);
    }

    [Fact]
    public void 締日でない日付から締め期間は求められない()
    {
        Assert.Throws<ArgumentException>(() => Day20.PeriodEndingOn(new DateOnly(2027, 3, 21)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(29)]
    [InlineData(31)]
    public void 締日は1から28か末日だけ(int value)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ClosingDay(value));
    }
}
