using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;

namespace BusinessCore.Domain.Tests.Masters;

public class ClosingScheduleTests
{
    private static readonly ClosingSchedule FiveTimes =
        ClosingSchedule.Create(ClosingType.Monthly, [7, 14, 21, 28, ClosingDay.EndOfMonthValue]);

    [Theory]
    [InlineData("2027-01-01", "2027-01-07")]
    [InlineData("2027-01-07", "2027-01-07")]
    [InlineData("2027-01-08", "2027-01-14")]
    [InlineData("2027-01-29", "2027-01-31")] // 29日以降は末日締め
    [InlineData("2027-02-28", "2027-02-28")] // 28日締めと末日が同じ日
    [InlineData("2026-12-31", "2026-12-31")]
    public void 複数の締日は取引日以降で一番近い締日(string transactionDate, string expected)
        => Assert.Equal(DateOnly.Parse(expected), FiveTimes.ClosingDateFor(DateOnly.Parse(transactionDate)));

    [Theory]
    [InlineData("2027-01-07", "2027-01-01")] // 前回締日は前月末
    [InlineData("2027-01-14", "2027-01-08")]
    [InlineData("2027-03-07", "2027-03-01")] // 2月は28日締めと末日が重なる
    public void 締め期間は前回締日の翌日から(string closingDate, string from)
        => Assert.Equal(
            (DateOnly.Parse(from), DateOnly.Parse(closingDate)),
            FiveTimes.PeriodEndingOn(DateOnly.Parse(closingDate)));

    [Fact]
    public void 二十九日以降は末日にまとめて重複を除く()
    {
        var schedule = ClosingSchedule.Create(ClosingType.Monthly, [31, 15, 29, ClosingDay.EndOfMonthValue, 15]);

        Assert.Equal([15, ClosingDay.EndOfMonthValue], schedule.Days.Select(d => d.Value));
        Assert.Equal("15日・末日締め", schedule.Label);
    }

    [Fact]
    public void 都度締めは取引日が締日()
    {
        var schedule = ClosingSchedule.Create(ClosingType.PerTransaction, [20]);
        var date = new DateOnly(2027, 1, 13);

        Assert.Empty(schedule.Days);
        Assert.Equal(date, schedule.ClosingDateFor(date));
        Assert.Equal((date, date), schedule.PeriodEndingOn(date));
    }

    [Theory]
    [InlineData(new int[0])]
    [InlineData(new[] { 0 })]
    [InlineData(new[] { 40 })]
    [InlineData(new[] { 1, 2, 3, 4, 5, 6, 7 })]
    public void 日付締めは1つから6つの正しい日(int[] days)
        => Assert.Throws<DomainException>(() => ClosingSchedule.Create(ClosingType.Monthly, days));

    [Fact]
    public void 締日から日数で入金予定日を決める()
    {
        var customer = new Customer { PaymentTerm = PaymentTermType.DaysAfterClosing, PaymentDaysAfter = 30 };

        Assert.Equal(new DateOnly(2027, 2, 12), customer.PaymentDueDateFor(new DateOnly(2027, 1, 13)));
    }

    [Theory]
    [InlineData(ClosingType.Monthly, 10, 25, true)]
    [InlineData(ClosingType.Monthly, 25, 10, false)] // 締める前に入金日が来る
    [InlineData(ClosingType.PerTransaction, 10, 25, false)]
    [InlineData(ClosingType.PerTransaction, 10, 99, true)]
    public void 当月払いは締日以降の入金日だけ(ClosingType type, int closingDay, int paymentDay, bool valid)
    {
        var customer = new Customer
        {
            ClosingType = type, ClosingDayValues = [closingDay], PaymentMonthOffset = 0, PaymentDayValue = paymentDay,
        };

        var error = Record.Exception(customer.NormalizeTerms);

        Assert.Equal(valid, error is null);
    }
}
