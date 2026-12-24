using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Tests.Sales;

public class SalesDateBasisTests
{
    private static readonly DateOnly Shipped = new(2027, 1, 19);
    private static readonly DateOnly Issued = new(2027, 1, 18);
    private static readonly DateOnly Delivered = new(2027, 1, 22);

    private static JournalEntry Journal(DateOnly date)
        => JournalEntry.Create(JournalSourceType.Sales, "JE", date, "売上", [JournalLine.OfDebit(1, 1), JournalLine.OfCredit(2, 1)]);

    private static SalesSlip Ship(RevenueRecognitionBasis basis, DateOnly? billing = null, DateOnly? delivery = null)
    {
        var order = new SalesOrder();
        order.SetContents(1, Issued, null, null, [new SalesOrderLineSpec(1, "商品", "個", 1, 100, TaxCategory.Standard)]);
        return SalesSlip.Ship(
            "SL", order, new Dictionary<int, decimal> { [1] = 1 }, Shipped, basis, 1,
            issueDate: Issued, deliveryDate: delivery ?? Delivered, billingDate: billing);
    }

    [Theory]
    [InlineData(RevenueRecognitionBasis.SalesDate, "2027-01-18")]
    [InlineData(RevenueRecognitionBasis.Shipment, "2027-01-19")]
    [InlineData(RevenueRecognitionBasis.Delivery, "2027-01-22")]
    public void 計上基準で売上の日付が決まる(RevenueRecognitionBasis basis, string expected)
    {
        var slip = Ship(basis);

        slip.Post(slip.PlannedSalesDate, s => Journal(s.SalesDate!.Value));

        Assert.Equal(DateOnly.Parse(expected), slip.SalesDate);
        Assert.Equal(slip.SalesDate, slip.BillingDate); // 請求日の指定がなければ計上日
        Assert.Equal(slip.SalesDate, slip.JournalEntry!.EntryDate);
    }

    [Fact]
    public void 請求日は次の締めに回すために後ろへ変えられる()
    {
        var slip = Ship(RevenueRecognitionBasis.Shipment, billing: new DateOnly(2027, 2, 1));
        slip.Post(slip.PlannedSalesDate, s => Journal(s.SalesDate!.Value));

        Assert.Equal(new DateOnly(2027, 2, 1), slip.BillingDate);
        slip.ChangeBillingDate(new DateOnly(2027, 3, 1));
        Assert.Equal(new DateOnly(2027, 3, 1), slip.BillingDate);
        Assert.Throws<DomainException>(() => slip.ChangeBillingDate(Shipped.AddDays(-1))); // 計上日より前にはできない

        // 締日より後の請求日の伝票は、締めに含められない。
        Assert.Throws<DomainException>(() => Invoice.Close(
            "IV", 1, new DateOnly(2027, 1, 31), null, new DateOnly(2027, 2, 28), false,
            ClosingSummary.Calculate(0, [slip], [], RoundingMode.Floor), [slip], [], (_, _) => Journal(Shipped)));
    }

    [Fact]
    public void 納品日は出荷日より前にできない()
        => Assert.Throws<DomainException>(() => Ship(RevenueRecognitionBasis.Delivery, delivery: Shipped.AddDays(-1)));
}
