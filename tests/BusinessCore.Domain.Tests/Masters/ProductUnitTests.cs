using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;

namespace BusinessCore.Domain.Tests.Masters;

public class ProductUnitTests
{
    [Fact]
    public void 単価が未登録なら基準単価に換算数量を掛ける()
    {
        var unit = new ProductUnit { ConversionQuantity = 24 };

        Assert.Equal(2_880m, unit.PriceFor(120m));
        // 小数3桁に丸める。
        Assert.Equal(33.467m, new ProductUnit { ConversionQuantity = 0.333m }.PriceFor(100.5m));
    }

    [Fact]
    public void 主要単位と在庫単位は_基準単位か追加した単位か空だけ選べる()
    {
        var product = new Product { UnitId = 1 };
        product.ValidateDefaultUnits([2, 3]);

        product.PrimaryUnitId = 1;
        product.StockUnitId = 3;
        product.ValidateDefaultUnits([2, 3]);

        product.PrimaryUnitId = 2;
        product.ValidateDefaultUnits([2, 3]);

        product.PrimaryUnitId = 9;
        Assert.Contains("主要単位", Assert.Throws<DomainException>(() => product.ValidateDefaultUnits([2, 3])).Message, StringComparison.Ordinal);

        product.PrimaryUnitId = null;
        product.StockUnitId = 9;
        Assert.Contains("在庫単位", Assert.Throws<DomainException>(() => product.ValidateDefaultUnits([2, 3])).Message, StringComparison.Ordinal);

        // 追加した単位から外すと、その単位は選べなくなる。
        product.StockUnitId = 3;
        Assert.Throws<DomainException>(() => product.ValidateDefaultUnits([2]));
    }

    [Fact]
    public void 単価を登録していればその単価を使う()
    {
        var unit = new ProductUnit { ConversionQuantity = 24, UnitPrice = 2_640m };

        Assert.Equal(2_640m, unit.PriceFor(120m));
    }

    [Fact]
    public void 基準単位のほかに登録できる単位は上限まで()
    {
        var units = Enumerable.Range(2, ProductUnit.MaxCount - 1).Select(i => (i, 6m, (decimal?)null)).ToList();
        ProductUnit.Validate(1, units);

        units.Add((99, 6m, null));
        Assert.Throws<DomainException>(() => ProductUnit.Validate(1, units));
    }

    [Fact]
    public void 基準単位や同じ単位の重複は登録できない()
    {
        Assert.Throws<DomainException>(() => ProductUnit.Validate(1, [(1, 6m, null)]));
        Assert.Throws<DomainException>(() => ProductUnit.Validate(1, [(2, 6m, null), (2, 12m, null)]));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1000000)]
    [InlineData(0.0001)]
    public void 換算数量は0より大きく小数3桁までで入力する(double conversion)
    {
        Assert.Throws<DomainException>(() => ProductUnit.Validate(1, [(2, (decimal)conversion, null)]));
    }

    [Fact]
    public void 単価は0以上で小数3桁まで()
    {
        Assert.Throws<DomainException>(() => ProductUnit.Validate(1, [(2, 6m, -1m)]));
        Assert.Throws<DomainException>(() => ProductUnit.Validate(1, [(2, 6m, 1.0001m)]));
        ProductUnit.Validate(1, [(2, 0.5m, 0m)]);
    }
}
