using BusinessCore.Application.Sales;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Tests.Sales;

/// <summary>輸出免税の取引の、区分の決め方と、受注・伝票の保存の確認。</summary>
public class ExportTradeTests
{
    private static readonly DateOnly Day = new(2032, 5, 10);

    private static SalesOrderLineSpec Line() => new(1, "商品", "個", 1, 1_000, TaxCategory.ExportExempt);

    [Theory]
    [InlineData(true, TaxCategory.Standard, TaxCategory.ExportExempt)]
    [InlineData(true, TaxCategory.Reduced, TaxCategory.ExportExempt)]
    [InlineData(true, TaxCategory.OutOfScope, TaxCategory.OutOfScope)]
    [InlineData(true, TaxCategory.Exempt, TaxCategory.Exempt)]
    [InlineData(true, TaxCategory.ExportExempt, TaxCategory.ExportExempt)]
    [InlineData(false, TaxCategory.Standard, TaxCategory.Standard)]
    [InlineData(false, TaxCategory.Reduced, TaxCategory.Reduced)]
    [InlineData(false, TaxCategory.ExportExempt, TaxCategory.ExportExempt)]
    public void 輸出免税の取引は標準と軽減の区分だけを輸出免税にする(bool export, TaxCategory product, TaxCategory expected)
        => Assert.Equal(expected, new ExportTrade(export).Decide(product));

    [Fact]
    public void 受注の取引は省略すると保存した値のまま()
    {
        var order = new SalesOrder();
        order.SetContents(1, Day, null, null, [Line()], isExportTrade: true);
        Assert.True(order.IsExportTrade);

        order.SetContents(1, Day, null, null, [Line()]);
        Assert.True(order.IsExportTrade);

        order.SetContents(1, Day, null, null, [Line()], isExportTrade: false);
        Assert.False(order.IsExportTrade);
    }

    [Fact]
    public void 直接売上は取引を保存する()
    {
        Assert.False(SalesSlip.Direct("SL", 1, 1, Day, TradeSettings.Default, [Line()]).IsExportTrade);

        var slip = SalesSlip.Direct("SL", 1, 1, Day, TradeSettings.Default, [Line()], isExportTrade: true);

        Assert.True(slip.IsExportTrade);
        Assert.Equal(0m, slip.TaxAmount);
    }
}
