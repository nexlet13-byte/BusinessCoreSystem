using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Tests.Sales;

public class LineCategoryTests
{
    private static readonly DateOnly OrderDate = new(2027, 1, 10);

    private static SalesOrder Order(params SalesOrderLineSpec[] lines)
    {
        var order = new SalesOrder();
        order.SetContents(1, OrderDate, null, null, lines.Length > 0 ? lines :
        [
            new SalesOrderLineSpec(1, "商品", "個", 10, 105, TaxCategory.Standard),
            new SalesOrderLineSpec(2, "商品B", "個", 4, 100, TaxCategory.Standard),
        ]);
        return order;
    }

    [Theory]
    [InlineData(LineBehavior.Normal, 315)]
    [InlineData(LineBehavior.Discount, -315)]
    [InlineData(LineBehavior.Sample, 0)]
    [InlineData(LineBehavior.Fee, 315)]
    [InlineData(LineBehavior.Misc, 315)]
    public void 区分の扱いで金額の符号が決まる(LineBehavior behavior, int expected)
        => Assert.Equal(expected, SalesOrderLine.CalculateAmount(3, 105, RoundingMode.Floor, behavior));

    [Fact]
    public void 値引きの行は消費税も減り出荷伝票に引き継ぐ()
    {
        var order = Order(
            new SalesOrderLineSpec(1, "商品", "個", 10, 100, TaxCategory.Standard),
            new SalesOrderLineSpec(null, "値引き", "式", 1, 200, TaxCategory.Standard, LineBehavior.Discount, "値引き"));

        var slip = SalesSlip.Ship(
            "SL", order, new Dictionary<int, decimal> { [1] = 10, [2] = 1 }, OrderDate, RevenueRecognitionBasis.Shipment, 1);

        Assert.Equal((800m, 80m), (slip.AmountExcludingTax, slip.TaxAmount));
        Assert.Null(slip.Lines[1].ProductId);
        Assert.Equal("値引き", slip.Lines[1].CategoryName);
    }

    [Fact]
    public void 失注にすると受注残が消え取り消すと戻る()
    {
        var order = Order();
        order.RecordShipment(1, 4);

        order.MarkLost(1);

        Assert.Equal((6m, 0m), (order.Lines[0].LostQuantity, order.Lines[0].RemainingQuantity));
        Assert.Equal(SalesOrderStatus.PartiallyShipped, order.Status);
        Assert.Throws<DomainException>(() => order.RecordShipment(1, 1));
        order.MarkLost(2);
        Assert.Equal(SalesOrderStatus.Shipped, order.Status);

        order.RestoreLost(1);
        Assert.Equal(6m, order.Lines[0].RemainingQuantity);
        Assert.Equal(SalesOrderStatus.PartiallyShipped, order.Status);
    }

    [Fact]
    public void 出荷せずにすべて失注にすると状態は失注で変更できない()
    {
        var order = Order();

        order.MarkLost(1);
        Assert.False(order.CanModify); // 失注がある受注は変更できない
        order.MarkLost(2);

        Assert.Equal(SalesOrderStatus.Lost, order.Status);
        Assert.Throws<DomainException>(() => order.RecordShipment(1, 1));
        Assert.Throws<DomainException>(() => order.MarkLost(1));
    }
}
