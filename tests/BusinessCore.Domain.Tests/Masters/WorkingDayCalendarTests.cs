using BusinessCore.Domain.Masters;

namespace BusinessCore.Domain.Tests.Masters;

public class WorkingDayCalendarTests
{
    // 2027年の大型連休（5/3〜5/5 が祝日、5/1・5/2 は土日）。
    private static readonly WorkingDayCalendar Calendar =
        new([new DateOnly(2027, 5, 3), new DateOnly(2027, 5, 4), new DateOnly(2027, 5, 5)]);

    [Theory]
    [InlineData("2027-05-03", HolidayAdjustment.Previous, "2027-04-30")]
    [InlineData("2027-05-03", HolidayAdjustment.Next, "2027-05-06")]
    [InlineData("2027-05-01", HolidayAdjustment.Next, "2027-05-06")] // 土日と祝日が続く
    [InlineData("2027-05-03", HolidayAdjustment.None, "2027-05-03")]
    [InlineData("2027-05-06", HolidayAdjustment.Previous, "2027-05-06")] // 営業日はそのまま
    public void 休日は指定した方向の営業日にする(string date, HolidayAdjustment adjustment, string expected)
        => Assert.Equal(DateOnly.Parse(expected), Calendar.Adjust(DateOnly.Parse(date), adjustment));

    [Fact]
    public void 締日より前になる場合は翌営業日にする()
        => Assert.Equal(
            new DateOnly(2027, 5, 6),
            Calendar.Adjust(new DateOnly(2027, 5, 2), HolidayAdjustment.Previous, notBefore: new DateOnly(2027, 5, 2)));

    [Theory]
    [InlineData(null, "2027-05-06")] // 指定なしは会社の設定（翌営業日）
    [InlineData(HolidayAdjustment.Previous, "2027-04-30")]
    public void 入金予定日は得意先か会社の設定で調整する(HolidayAdjustment? customerSetting, string expected)
    {
        // 末日締め・翌々月3日払い。2027年3月締めの入金日は5月3日（祝日）。
        var customer = new Customer { PaymentMonthOffset = 2, PaymentDayValue = 3, HolidayAdjustment = customerSetting };

        var due = customer.PaymentDueDateFor(new DateOnly(2027, 3, 31), Calendar, HolidayAdjustment.Next);

        Assert.Equal(DateOnly.Parse(expected), due);
    }
}
