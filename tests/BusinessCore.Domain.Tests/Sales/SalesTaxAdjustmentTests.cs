using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Tests.Sales;

public class SalesTaxAdjustmentTests
{
    private static readonly DateOnly OrderDate = new(2027, 1, 10);
    private static readonly TradeSettings Slip = new(TaxCalculationUnit.Slip, RoundingMode.Floor, RoundingMode.Floor);

    /// <summary>105円×1個が3行（税抜315円、自動計算の消費税31円）。</summary>
    private static SalesOrder Order(TradeSettings? settings = null)
    {
        var order = new SalesOrder();
        var line = new SalesOrderLineSpec(1, "商品", "個", 1, 105, TaxCategory.Standard);
        order.SetContents(1, OrderDate, null, null, [line, line, line], settings ?? Slip);
        return order;
    }

    private static Dictionary<TaxCategory, decimal> Entered(decimal tax) => new() { [TaxCategory.Standard] = tax };

    private static decimal TaxOf(SalesOrder order)
        => order.CalculateTax().Sum(t => t.TaxAmount);

    [Fact]
    public void 設定を指定せずに明細を変えても受注した時点の設定を使う()
    {
        var order = Order(new TradeSettings(TaxCalculationUnit.Line, RoundingMode.Ceiling, RoundingMode.Floor));

        order.SetContents(1, OrderDate, null, null, [new SalesOrderLineSpec(1, "商品", "個", 1, 105, TaxCategory.Standard)]);

        Assert.Equal(TaxCalculationUnit.Line, order.TaxUnit);
        Assert.Equal(11m, TaxOf(order));
    }

    [Theory]
    [InlineData(28)]
    [InlineData(32)]
    [InlineData(34)]
    public void 伝票単位では行数の範囲内で消費税を上書きできる(int tax)
    {
        var order = Order();

        order.SetTaxAdjustments(Entered(tax));

        Assert.Equal(tax, TaxOf(order));
    }

    [Theory]
    [InlineData(27)]
    [InlineData(35)]
    [InlineData(31.5)]
    [InlineData(-1)]
    public void 差が大きすぎる値や円未満は入力できない(double tax)
        => Assert.Throws<DomainException>(() => Order().SetTaxAdjustments(Entered((decimal)tax)));

    [Fact]
    public void 端数処理の範囲を外れる値には注意を出す()
    {
        var order = Order();

        order.SetTaxAdjustments(Entered(32));
        Assert.Null(order.CalculateTax().Single().Warning); // 31.5 の切り上げは範囲内

        order.SetTaxAdjustments(Entered(33));
        Assert.NotNull(order.CalculateTax().Single().Warning);
    }

    [Fact]
    public void 伝票単位でない得意先では保存しない()
    {
        var order = Order(TradeSettings.Default);

        order.SetTaxAdjustments(Entered(32));

        Assert.Empty(order.TaxAdjustments);
        Assert.Equal(31m, TaxOf(order));
    }

    [Fact]
    public void 明細を変えて範囲外になったら入力し直しになる()
    {
        var order = Order();
        order.SetTaxAdjustments(Entered(32));

        order.SetContents(1, OrderDate, null, null, [new SalesOrderLineSpec(1, "商品", "個", 10, 105, TaxCategory.Standard)]);

        Assert.Throws<DomainException>(() => order.SetTaxAdjustments(Entered(32)));
    }

    [Fact]
    public void 入力を空にすると自動計算に戻る()
    {
        var order = Order();
        order.SetTaxAdjustments(Entered(32));

        order.SetTaxAdjustments(new Dictionary<TaxCategory, decimal>());

        Assert.Empty(order.TaxAdjustments);
        Assert.Equal(31m, TaxOf(order));
    }

    [Theory]
    [InlineData(RoundingMode.Floor, 369)]
    [InlineData(RoundingMode.HalfUp, 369)]
    [InlineData(RoundingMode.Ceiling, 370)]
    public void 明細金額の円未満は設定に従って丸める(RoundingMode rounding, int expected)
        => Assert.Equal(expected, SalesOrderLine.CalculateAmount(3.5m, 105.5m, rounding)); // 369.25
}
