using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;

namespace BusinessCore.Domain.Tests.Masters;

/// <summary>商品の在庫区分・評価方法・基準単位を変えられる条件。</summary>
public class ProductChangeRuleTests
{
    [Theory]
    [InlineData(InventoryControl.None, InventoryControl.ByWarehouse)]
    [InlineData(InventoryControl.ByWarehouse, InventoryControl.None)]
    public void 在庫が残っているときは_在庫区分を変えられない(InventoryControl from, InventoryControl to)
    {
        var product = new Product { InventoryControl = from };

        var ex = Assert.Throws<DomainException>(() => product.EnsureInventorySettingsChangeable(to, product.InventoryValuation, hasStock: true));

        Assert.Equal(Product.StockRemainsMessage, ex.Message);
    }

    [Fact]
    public void 在庫が残っているときは_評価方法も変えられない()
    {
        var product = new Product { InventoryControl = InventoryControl.ByWarehouse, InventoryValuation = InventoryValuation.MovingAverage };

        Assert.Throws<DomainException>(() => product.EnsureInventorySettingsChangeable(InventoryControl.ByWarehouse, InventoryValuation.Fifo, hasStock: true));
    }

    [Fact]
    public void 在庫が残っていなければ変えられ_変えないときは在庫が残っていても通る()
    {
        var product = new Product { InventoryControl = InventoryControl.ByWarehouse, InventoryValuation = InventoryValuation.MovingAverage };

        product.EnsureInventorySettingsChangeable(InventoryControl.None, InventoryValuation.Fifo, hasStock: false);
        product.EnsureInventorySettingsChangeable(InventoryControl.ByWarehouse, InventoryValuation.MovingAverage, hasStock: true);
    }

    [Fact]
    public void 基準単位は_使われているときは変えられず_同じ単位か使われていなければ通る()
    {
        var product = new Product { UnitId = 1 };

        var ex = Assert.Throws<DomainException>(() => product.EnsureBaseUnitChangeable(2, inUse: true));
        Assert.Equal(Product.BaseUnitInUseMessage, ex.Message);
        product.EnsureBaseUnitChangeable(1, inUse: true);
        product.EnsureBaseUnitChangeable(2, inUse: false);
    }
}
