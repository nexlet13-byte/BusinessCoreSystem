using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Tests.Sales;

/// <summary>受注の変更・出荷・失注・出荷取消の、してはいけない操作の入力チェック。</summary>
public class SalesOrderGuardTests
{
    private static readonly DateOnly Day = new(2027, 1, 10);

    private static SalesOrderLineSpec Item(decimal quantity = 10, LineBehavior behavior = LineBehavior.Normal)
        => new(1, "商品", "個", quantity, 100, TaxCategory.Standard, behavior);

    private static SalesOrder Order(decimal quantity = 10)
    {
        var order = new SalesOrder();
        order.SetContents(1, Day, null, null, [Item(quantity)]);
        return order;
    }

    [Fact]
    public void 受注内容の入力を確かめる()
    {
        var order = Order();
        Assert.Throws<ArgumentNullException>(() => order.SetContents(1, Day, null, null, null!));
        Assert.Throws<DomainException>(() => order.SetContents(1, Day, null, null, []));
        Assert.Throws<DomainException>(() => order.SetContents(1, Day, null, null, Enumerable.Repeat(Item(), SalesOrder.MaxLines + 1).ToList()));
        Assert.Throws<DomainException>(() => order.SetContents(1, Day, Day.AddDays(-1), null, [Item()]));

        order.SetContents(1, Day, null, "  備考 ", [Item()], TradeSettings.Default);
        Assert.Equal("備考", order.Note);
    }

    [Fact]
    public void 出荷できない受注と数量()
    {
        var order = Order();
        Assert.Throws<DomainException>(() => order.RecordShipment(9, 1));
        Assert.Throws<DomainException>(() => order.RecordShipment(1, 0));
        Assert.Throws<DomainException>(() => order.RecordShipment(1, 11));

        order.RecordShipment(1, 10);
        Assert.Equal(SalesOrderStatus.Shipped, order.Status);
        Assert.Throws<DomainException>(() => order.RecordShipment(1, 1));

        var cancelled = Order();
        cancelled.Cancel();
        Assert.Throws<DomainException>(() => cancelled.RecordShipment(1, 1));
    }

    [Fact]
    public void 失注と戻しの入力を確かめる()
    {
        var order = Order();
        Assert.Throws<DomainException>(() => order.MarkLost(9));
        Assert.Throws<DomainException>(() => order.RestoreLost(1));

        order.MarkLost(1);
        Assert.Equal(SalesOrderStatus.Lost, order.Status);
        Assert.Throws<DomainException>(() => order.MarkLost(1));

        order.RestoreLost(1);
        Assert.Equal(SalesOrderStatus.Ordered, order.Status);

        var cancelled = Order();
        cancelled.Cancel();
        Assert.Throws<DomainException>(() => cancelled.MarkLost(1));
        Assert.Throws<DomainException>(() => cancelled.RestoreLost(1));
    }

    [Fact]
    public void 出荷の取消で戻せる数量を確かめる()
    {
        var order = Order();
        order.RecordShipment(1, 4);
        Assert.Throws<DomainException>(() => order.CancelShipment(9, 1));
        Assert.Throws<DomainException>(() => order.CancelShipment(1, 0));
        Assert.Throws<DomainException>(() => order.CancelShipment(1, 5));

        order.CancelShipment(1, 4);
        Assert.Equal(SalesOrderStatus.Ordered, order.Status);
    }

    [Fact]
    public void サンプルは基準単位でも金額が0()
    {
        var order = new SalesOrder();
        order.SetContents(1, Day, null, null, [Item(5, LineBehavior.Sample)]);
        Assert.Equal(0, order.Lines[0].AmountOfBaseQuantity(5, RoundingMode.Floor));

        var normal = Order();
        Assert.Equal(300, normal.Lines[0].AmountOfBaseQuantity(3, RoundingMode.Floor));
    }
}
