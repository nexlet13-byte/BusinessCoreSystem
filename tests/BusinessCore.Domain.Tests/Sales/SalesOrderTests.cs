using BusinessCore.Domain.Common;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Tests.Sales;

public class SalesOrderTests
{
    private static readonly DateOnly OrderDate = new(2027, 1, 10);

    private static SalesOrderLineSpec Line(decimal quantity = 10, decimal unitPrice = 100, int productId = 1)
        => new(productId, "商品", "個", quantity, unitPrice, TaxCategory.Standard);

    private static SalesOrder Order(params SalesOrderLineSpec[] lines)
    {
        var order = new SalesOrder();
        order.SetContents(1, OrderDate, null, null, lines);
        return order;
    }

    [Fact]
    public void 明細の金額は1円未満を切り捨てて合計する()
    {
        // 3.5 × 105.5 = 369.25 → 369
        var order = Order(Line(3.5m, 105.5m), Line(2, 1_000));

        Assert.Equal(369m, order.Lines[0].Amount);
        Assert.Equal(2_369m, order.AmountExcludingTax);
        Assert.Equal([1, 2], order.Lines.Select(l => l.LineNo));
    }

    [Fact]
    public void 明細を減らして変更すると余った行は削除される()
    {
        var order = Order(Line(), Line(), Line());

        order.SetContents(1, OrderDate, null, null, [Line(5)]);

        var line = Assert.Single(order.Lines);
        Assert.Equal(5m, line.Quantity);
    }

    [Theory]
    [InlineData(0, 100)]
    [InlineData(-1, 100)]
    [InlineData(1, -1)]
    [InlineData(1.005, 100)]
    [InlineData(1, 100.0005)]
    public void 不正な数量や単価は登録できない(double quantity, double unitPrice)
    {
        Assert.Throws<DomainException>(() => Order(Line((decimal)quantity, (decimal)unitPrice)));
    }

    [Fact]
    public void 単価は小数第3位まで登録でき金額は円単位になる()
    {
        // 3 × 12.345 = 37.035 → 37
        var order = Order(Line(3, 12.345m));

        Assert.Equal(12.345m, order.Lines[0].UnitPrice);
        Assert.Equal(37m, order.Lines[0].Amount);
    }

    [Fact]
    public void 明細がない受注は登録できない()
    {
        Assert.Throws<DomainException>(() => Order());
    }

    [Fact]
    public void 希望納期は受注日より前にできない()
    {
        var order = new SalesOrder();

        Assert.Throws<DomainException>(() => order.SetContents(1, OrderDate, OrderDate.AddDays(-1), null, [Line()]));
    }

    [Fact]
    public void 一部出荷と全部出荷で状態が変わる()
    {
        var order = Order(Line(10), Line(5));

        order.RecordShipment(1, 4);
        Assert.Equal(SalesOrderStatus.PartiallyShipped, order.Status);
        Assert.Equal(6m, order.Lines[0].RemainingQuantity);

        order.RecordShipment(1, 6);
        order.RecordShipment(2, 5);
        Assert.Equal(SalesOrderStatus.Shipped, order.Status);
    }

    [Fact]
    public void 受注残を超える出荷はできない()
    {
        var order = Order(Line(10));

        Assert.Throws<DomainException>(() => order.RecordShipment(1, 10.01m));
    }

    [Fact]
    public void 出荷が始まった受注は変更も取消もできない()
    {
        var order = Order(Line(10));
        order.RecordShipment(1, 1);

        Assert.Throws<DomainException>(order.Cancel);
        Assert.Throws<DomainException>(() => order.SetContents(1, OrderDate, null, null, [Line()]));
    }

    [Fact]
    public void 取り消した受注は出荷できない()
    {
        var order = Order(Line(10));
        order.Cancel();

        Assert.Equal(SalesOrderStatus.Cancelled, order.Status);
        Assert.Throws<DomainException>(() => order.RecordShipment(1, 1));
    }
}
