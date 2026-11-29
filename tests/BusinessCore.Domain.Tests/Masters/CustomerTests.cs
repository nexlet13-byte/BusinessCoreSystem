using BusinessCore.Domain.Masters;

namespace BusinessCore.Domain.Tests.Masters;

public class CustomerTests
{
    [Fact]
    public void 末日締め翌月末払い()
    {
        var customer = new Customer { ClosingDayValues = [ClosingDay.EndOfMonthValue], PaymentMonthOffset = 1, PaymentDayValue = ClosingDay.EndOfMonthValue };

        Assert.Equal(new DateOnly(2027, 2, 28), customer.PaymentDueDateFor(new DateOnly(2027, 1, 31)));
    }

    [Fact]
    public void 二十日締め翌月10日払い()
    {
        var customer = new Customer { ClosingDayValues = [20], PaymentMonthOffset = 1, PaymentDayValue = 10 };

        Assert.Equal(new DateOnly(2027, 2, 10), customer.PaymentDueDateFor(new DateOnly(2027, 1, 20)));
    }

    [Fact]
    public void 二十日締め翌々月末払いで年をまたぐ()
    {
        var customer = new Customer { ClosingDayValues = [20], PaymentMonthOffset = 2, PaymentDayValue = ClosingDay.EndOfMonthValue };

        Assert.Equal(new DateOnly(2027, 2, 28), customer.PaymentDueDateFor(new DateOnly(2026, 12, 20)));
    }
}
