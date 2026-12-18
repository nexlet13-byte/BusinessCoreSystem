using BusinessCore.Domain.Common;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Tests.Sales;

public class DirectSaleTests
{
    private static readonly DateOnly Day = new(2027, 1, 10);

    private static JournalEntry Journal(SalesSlip slip)
        => JournalEntry.Create(JournalSourceType.Sales, "JE", Day, "売上",
            [
                JournalLine.OfDebit(1, slip.AmountIncludingTax),
                JournalLine.OfCredit(2, slip.AmountExcludingTax),
                JournalLine.OfCredit(3, slip.TaxAmount),
            ]);

    private static SalesOrderLineSpec Line(
        int quantity, decimal price, LineBehavior behavior = LineBehavior.Normal, decimal? amount = null)
        => new(1, "商品", "個", quantity, price, TaxCategory.Standard, behavior, "区分", amount);

    private static SalesSlip Direct(params SalesOrderLineSpec[] lines)
        => SalesSlip.Direct("SL", 1, 1, Day, TradeSettings.Default, lines);

    [Fact]
    public void 返品だけの直接売上は金額と仕訳がマイナス()
    {
        var slip = Direct(Line(2, 500, LineBehavior.Return));

        slip.Post(Day, Journal);

        Assert.Null(slip.SalesOrderId);
        Assert.Equal((-1000m, -100m), (slip.AmountExcludingTax, slip.TaxAmount));
        Assert.Equal(-1100m, slip.JournalEntry!.TotalDebit);

        // 受注がなくても赤伝で打ち消せる。
        var red = slip.Reverse("SL2", Day, order: null, j => j.Reverse("JE2", Day, "赤"));
        Assert.Equal(1100m, red.AmountIncludingTax);
    }

    [Theory]
    [InlineData(1, "100.1234", null)]
    [InlineData(1, "100", "900.04")]
    public void 保存できない桁の単価や円未満の金額は受け付けない(int quantity, string price, string? amount)
    {
        var line = Line(quantity, decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture),
            LineBehavior.Normal,
            amount is null ? null : decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture));

        Assert.Throws<DomainException>(() => Direct(line));
    }

    [Fact]
    public void 数量の桁と換算数量の範囲を確認する()
    {
        Assert.Throws<DomainException>(() => Direct(new SalesOrderLineSpec(1, "商品", "個", 1.234m, 100, TaxCategory.Standard)));
        Assert.Throws<DomainException>(() => Direct(new SalesOrderLineSpec(1, "商品", "個", 1, 100, TaxCategory.Standard, ConversionQuantity: 0)));
    }

    [Fact]
    public void 割戻しと値引きもマイナスになる()
    {
        var slip = Direct(Line(10, 100), Line(1, 50, LineBehavior.Rebate), Line(1, 30, LineBehavior.Discount));

        Assert.Equal(920m, slip.AmountExcludingTax);
    }

    [Fact]
    public void サンプルだけの伝票は仕訳を作らずに計上できる()
    {
        var slip = Direct(Line(3, 500, LineBehavior.Sample));

        slip.Post(Day, Journal);

        Assert.Equal(SalesSlipStatus.Posted, slip.Status);
        Assert.Equal(0m, slip.AmountIncludingTax);
        Assert.Null(slip.JournalEntry);
    }

    [Fact]
    public void 金額を直接変えると印が付き消費税は変えた金額で計算する()
    {
        var slip = Direct(Line(3, 105, amount: 300), Line(1, 100, LineBehavior.Discount, amount: 40));

        Assert.Equal(new[] { 300m, -40m }, slip.Lines.Select(l => l.Amount));
        Assert.True(slip.Lines.All(l => l.IsAmountOverridden));
        Assert.Equal(26m, slip.TaxAmount);
    }

    [Theory]
    [InlineData(3, 300, true)] // 一度で全部出荷：受注で変えた金額を引き継ぐ
    [InlineData(2, 210, false)] // 分割：数量×単価
    public void 受注で変えた金額は全量の出荷で引き継ぐ(int shipped, int expected, bool overridden)
    {
        var order = new SalesOrder();
        order.SetContents(1, Day, null, null, [Line(3, 105, amount: 300)]);

        var slip = SalesSlip.Ship(
            "SL", order, new Dictionary<int, decimal> { [1] = shipped }, Day, RevenueRecognitionBasis.Shipment, 1);

        Assert.Equal(expected, slip.AmountExcludingTax);
        Assert.Equal(overridden, slip.Lines[0].IsAmountOverridden);
    }
}
