using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Tests.Sales;

public class SalesSlipTests
{
    private const int Receivable = 1;
    private const int Revenue = 2;
    private const int TaxReceived = 3;

    private static readonly DateOnly OrderDate = new(2027, 1, 10);

    private static SalesOrder Order(TradeSettings? settings = null)
    {
        var order = new SalesOrder();
        order.SetContents(
            1, OrderDate, null, null,
            [
                new SalesOrderLineSpec(10, "商品A", "個", 10, 105, TaxCategory.Standard),
                new SalesOrderLineSpec(11, "商品B", "箱", 3, 1000, TaxCategory.Reduced),
            ],
            settings ?? TradeSettings.Default);
        return order;
    }

    private static JournalEntry Journal(SalesSlip slip)
        => JournalEntry.Create(JournalSourceType.Sales, "JE1", slip.SalesDate!.Value, "売上",
            [
                JournalLine.OfDebit(Receivable, slip.AmountIncludingTax, slip.BillingCustomerId),
                JournalLine.OfCredit(Revenue, slip.AmountExcludingTax),
                JournalLine.OfCredit(TaxReceived, slip.TaxAmount),
            ]);

    private static SalesSlip Ship(SalesOrder order, decimal first, decimal second = 0)
        => SalesSlip.Ship(
            "SL1", order, new Dictionary<int, decimal> { [1] = first, [2] = second }, OrderDate.AddDays(1),
            RevenueRecognitionBasis.Shipment, billingCustomerId: 9);

    [Fact]
    public void 分割出荷すると出荷した分だけの伝票になり受注は一部出荷になる()
    {
        var order = Order();

        var slip = Ship(order, 4);

        var line = Assert.Single(slip.Lines);
        Assert.Equal((4m, 420m), (line.Quantity, line.Amount));
        Assert.Equal((420m, 42m), (slip.AmountExcludingTax, slip.TaxAmount));
        Assert.Equal(SalesOrderStatus.PartiallyShipped, order.Status);
        Assert.Equal(6m, order.Lines[0].RemainingQuantity);

        Ship(order, 6, 3);
        Assert.Equal(SalesOrderStatus.Shipped, order.Status);
    }

    [Fact]
    public void 受注残を超える出荷や数量のない出荷はできない()
    {
        Assert.Throws<DomainException>(() => Ship(Order(), 11));
        Assert.Throws<DomainException>(() => Ship(Order(), 0));
    }

    [Fact]
    public void 計上すると借方と貸方が一致する仕訳ができる()
    {
        var slip = Ship(Order(), 10, 3);

        slip.Post(slip.ShipmentDate, Journal);

        Assert.Equal(SalesSlipStatus.Posted, slip.Status);
        // 1,050円×10% = 105円、3,000円×8% = 240円
        Assert.Equal((4050m, 345m), (slip.AmountExcludingTax, slip.TaxAmount));
        Assert.Equal(4395m, slip.JournalEntry!.TotalDebit);
        Assert.Equal(slip.JournalEntry.TotalDebit, slip.JournalEntry.TotalCredit);
        Assert.Equal(9, slip.JournalEntry.Lines[0].CustomerId);
    }

    [Fact]
    public void 赤伝は金額と仕訳をマイナスにして受注残を戻す()
    {
        var order = Order();
        var slip = Ship(order, 10, 3);
        slip.Post(slip.ShipmentDate, Journal);

        var red = slip.Reverse("SL2", slip.ShipmentDate.AddDays(1), order, j => j.Reverse("JE2", slip.ShipmentDate.AddDays(1), "赤"));

        Assert.Equal(SalesSlipStatus.Reversed, slip.Status);
        Assert.Equal(-slip.AmountIncludingTax, red.AmountIncludingTax);
        Assert.Equal(-slip.JournalEntry!.TotalDebit, red.JournalEntry!.TotalDebit);
        Assert.Equal(red.JournalEntry.TotalDebit, red.JournalEntry.TotalCredit);
        Assert.Equal(SalesOrderStatus.Ordered, order.Status);
        Assert.Equal(10m, order.Lines[0].RemainingQuantity);
        Assert.Throws<DomainException>(() => slip.Reverse("SL3", red.ShipmentDate, order, j => j));
        Assert.Throws<DomainException>(() => red.Reverse("SL4", red.ShipmentDate, order, j => j));
    }

    [Fact]
    public void 未検収の出荷は赤伝なしで取り消せる()
    {
        var order = Order();
        var slip = Ship(order, 4);

        slip.CancelShipment(order);

        Assert.Equal(SalesSlipStatus.Cancelled, slip.Status);
        Assert.Equal(SalesOrderStatus.Ordered, order.Status);
        Assert.Throws<DomainException>(() => slip.Post(slip.ShipmentDate, Journal));
    }

    [Fact]
    public void 出荷日と計上日の前後関係を確認する()
    {
        Assert.Throws<DomainException>(() => SalesSlip.Ship(
            "SL1", Order(), new Dictionary<int, decimal> { [1] = 1 }, OrderDate.AddDays(-1),
            RevenueRecognitionBasis.Shipment, 1));

        var slip = Ship(Order(), 1);
        Assert.Throws<DomainException>(() => slip.Post(slip.ShipmentDate.AddDays(-1), Journal));
    }

    [Fact]
    public void 伝票単位の手入力の消費税を計上に使う()
    {
        var order = Order(new TradeSettings(TaxCalculationUnit.Slip, RoundingMode.Floor, RoundingMode.Floor));
        var slip = SalesSlip.Ship(
            "SL1", order, new Dictionary<int, decimal> { [1] = 3 }, OrderDate, RevenueRecognitionBasis.Acceptance, 1,
            new Dictionary<TaxCategory, decimal> { [TaxCategory.Standard] = 32 }); // 315円 → 自動は31円

        slip.Post(OrderDate.AddDays(5), Journal);

        Assert.Equal(32m, slip.TaxAmount);
        Assert.True(slip.Taxes.Single().IsAdjusted);
    }

    [Fact]
    public void 借方と貸方が一致しない仕訳は作れない()
        => Assert.Throws<DomainException>(() => JournalEntry.Create(JournalSourceType.Sales, "JE", OrderDate, "誤り",
            [JournalLine.OfDebit(Receivable, 100), JournalLine.OfCredit(Revenue, 99)]));
}
