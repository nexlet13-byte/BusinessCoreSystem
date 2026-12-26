using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;

namespace BusinessCore.Domain.Tests.Masters;

public class SupplierAndInventoryTests
{
    [Theory]
    [InlineData(99, 1, 99, "2027-01-31", "2027-02-28")] // 末日締め翌月末払い
    [InlineData(20, 1, 10, "2027-01-20", "2027-02-10")] // 20日締め翌月10日払い
    [InlineData(25, 2, 99, "2026-12-25", "2027-02-28")] // 年をまたぎ、翌々月末
    [InlineData(10, 0, 25, "2027-03-10", "2027-03-25")] // 当月払い
    public void 締日から支払予定日を求める(int closing, int monthOffset, int day, string closingDate, string expected)
    {
        var supplier = new Supplier { ClosingDayValue = closing, PaymentMonthOffset = monthOffset, PaymentDayValue = day };
        Assert.Equal(DateOnly.Parse(expected), supplier.PaymentDueDateFor(DateOnly.Parse(closingDate)));
    }

    [Theory]
    [InlineData(20, 0, 10, true)] // 当月払いで、支払日が締日より前
    [InlineData(20, 0, 20, false)] // 同じ日はよい
    [InlineData(20, 1, 10, false)] // 翌月払いなら、日の前後は問わない
    public void 当月払いは支払日が締日以降であること(int closing, int monthOffset, int day, bool rejected)
    {
        var supplier = new Supplier { ClosingDayValue = closing, PaymentMonthOffset = monthOffset, PaymentDayValue = day };
        if (rejected)
        {
            Assert.Throws<DomainException>(supplier.NormalizeTerms);
        }
        else
        {
            supplier.NormalizeTerms();
        }
    }

    [Fact]
    public void 在庫を管理しない商品は_原価の更新方法が固定だけ()
    {
        var product = new Product { InventoryControl = InventoryControl.None, CostUpdateMethod = CostUpdateMethod.Fixed };
        product.ValidateInventorySettings();

        product.CostUpdateMethod = CostUpdateMethod.LastPurchase;
        Assert.Throws<DomainException>(product.ValidateInventorySettings);
        product.CostUpdateMethod = CostUpdateMethod.MovingAverage;
        Assert.Throws<DomainException>(product.ValidateInventorySettings);
    }

    [Theory]
    [InlineData(CostUpdateMethod.Fixed)]
    [InlineData(CostUpdateMethod.LastPurchase)]
    [InlineData(CostUpdateMethod.MovingAverage)]
    public void 商品と倉庫で管理する商品は_固定_最終仕入_移動平均を選べる(CostUpdateMethod method)
    {
        var product = new Product { InventoryControl = InventoryControl.ByWarehouse, CostUpdateMethod = method };
        product.ValidateInventorySettings();
    }

    [Fact]
    public void ロット管理_先入先出法_先入先出の更新方法は選べない()
    {
        Assert.Throws<DomainException>(new Product { InventoryControl = InventoryControl.ByLot }.ValidateInventorySettings);
        Assert.Throws<DomainException>(new Product { InventoryControl = InventoryControl.ByWarehouse, InventoryValuation = InventoryValuation.Fifo }.ValidateInventorySettings);
        Assert.Throws<DomainException>(new Product { InventoryControl = InventoryControl.ByWarehouse, CostUpdateMethod = CostUpdateMethod.Fifo }.ValidateInventorySettings);
        Assert.Throws<DomainException>(new Product { InventoryControl = (InventoryControl)99 }.ValidateInventorySettings);
        Assert.Throws<DomainException>(new Product { InventoryControl = InventoryControl.ByWarehouse, CostUpdateMethod = (CostUpdateMethod)99 }.ValidateInventorySettings);
    }
}
