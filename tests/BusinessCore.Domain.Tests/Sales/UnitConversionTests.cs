using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Tests.Sales;

public class UnitConversionTests
{
    private static readonly DateOnly Day = new(2027, 1, 10);

    private static JournalEntry Journal(SalesSlip slip)
        => JournalEntry.Create(JournalSourceType.Sales, "JE", Day, "売上",
            [
                JournalLine.OfDebit(1, slip.AmountIncludingTax),
                JournalLine.OfCredit(2, slip.AmountExcludingTax),
                JournalLine.OfCredit(3, slip.TaxAmount),
            ]);

    /// <summary>2ケース（1ケース24本、1ケース2,880円）の受注。</summary>
    private static SalesOrder CaseOrder()
    {
        var order = new SalesOrder();
        order.SetContents(
            1, Day, null, null,
            [new SalesOrderLineSpec(1, "ペットボトル", "ケース", 2, 2_880, TaxCategory.Standard, ConversionQuantity: 24, BaseUnit: "本")]);
        return order;
    }

    private static SalesSlip Ship(SalesOrder order, decimal quantity)
        => SalesSlip.Ship("SL", order, new Dictionary<int, decimal> { [1] = quantity }, Day, RevenueRecognitionBasis.Shipment, 1);

    [Fact]
    public void 受注残は基準単位で持つ()
    {
        var line = CaseOrder().Lines[0];

        Assert.Equal((2m, 48m, 48m), (line.Quantity, line.BaseQuantity, line.RemainingQuantity));
        Assert.Equal(("ケース", "本", 24m), (line.Unit, line.BaseUnit, line.ConversionQuantity));
        Assert.Equal(5_760m, line.Amount);
    }

    [Fact]
    public void 一部を出荷しても残りは端数なく基準単位で分かる()
    {
        var order = CaseOrder();

        // 0.5ケース（12本）を出荷。
        var slip = Ship(order, 0.5m);
        var line = order.Lines[0];

        Assert.Equal((12m, 36m), (line.ShippedQuantity, line.RemainingQuantity));
        Assert.Equal((0.5m, 12m, 24m), (slip.Lines[0].Quantity, slip.Lines[0].BaseQuantity, slip.Lines[0].ConversionQuantity));
        Assert.Equal(1_440m, slip.AmountExcludingTax);
        Assert.Equal(SalesOrderStatus.PartiallyShipped, order.Status);

        // 残りは1ケースと12本。
        Assert.Equal((1m, 12m), ProductUnit.Split(line.RemainingQuantity, line.ConversionQuantity));
    }

    [Fact]
    public void 受注残の全量を出荷すると出荷済になる()
    {
        var order = CaseOrder();

        Ship(order, 1.5m);
        Ship(order, 0.5m);

        Assert.Equal((48m, 0m), (order.Lines[0].ShippedQuantity, order.Lines[0].RemainingQuantity));
        Assert.Equal(SalesOrderStatus.Shipped, order.Status);
    }

    [Fact]
    public void 受注残を超える出荷はできない()
    {
        var order = CaseOrder();
        Ship(order, 1.5m);

        Assert.Throws<DomainException>(() => Ship(order, 1m));
    }

    [Fact]
    public void 出荷の取消で基準単位の受注残に戻る()
    {
        var order = CaseOrder();
        var slip = Ship(order, 1m);

        slip.CancelShipment(order);

        Assert.Equal((0m, 48m), (order.Lines[0].ShippedQuantity, order.Lines[0].RemainingQuantity));
        Assert.Equal(SalesOrderStatus.Ordered, order.Status);
    }

    [Fact]
    public void 赤伝と訂正は基準単位で受注残を動かす()
    {
        var order = CaseOrder();
        var slip = Ship(order, 1m);
        slip.Post(Day, Journal);

        // 1ケースを 0.75 ケースに訂正する。
        var (red, corrected) = slip.Correct(
            "SL2", "SL3", [new SlipLineCorrection(1, 0.75m, 2_880)], order,
            j => j.Reverse("JE2", Day, "訂正"), Journal);

        Assert.Equal((-24m, 24m), (red.Lines[0].BaseQuantity, slip.Lines[0].BaseQuantity));
        Assert.Equal((18m, 30m), (order.Lines[0].ShippedQuantity, order.Lines[0].RemainingQuantity));
        Assert.Equal(("本", 24m), (corrected.Lines[0].BaseUnit, corrected.Lines[0].ConversionQuantity));
    }

    [Fact]
    public void 直接売上の明細も換算数量を持つ()
    {
        var slip = SalesSlip.Direct(
            "SL", 1, 1, Day, TradeSettings.Default,
            [new SalesOrderLineSpec(1, "ペットボトル", "ケース", 3, 2_880, TaxCategory.Standard, ConversionQuantity: 24, BaseUnit: "本")]);

        Assert.Equal((72m, "本"), (slip.Lines[0].BaseQuantity, slip.Lines[0].BaseUnit));
    }

    [Fact]
    public void 換算数量を指定しなければ基準単位と同じ()
    {
        var line = new SalesOrder();
        line.SetContents(1, Day, null, null, [new SalesOrderLineSpec(1, "商品", "個", 10, 100, TaxCategory.Standard)]);

        Assert.Equal((1m, "個", 10m), (line.Lines[0].ConversionQuantity, line.Lines[0].BaseUnit, line.Lines[0].BaseQuantity));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1000000)]
    [InlineData(0.0001)]
    public void 換算数量は0より大きく小数3桁までで指定する(double conversion)
    {
        var order = new SalesOrder();

        Assert.Throws<DomainException>(() => order.SetContents(
            1, Day, null, null,
            [new SalesOrderLineSpec(1, "商品", "ケース", 1, 100, TaxCategory.Standard, ConversionQuantity: (decimal)conversion)]));
    }

    [Theory]
    [InlineData(38, 24, 1, 14)]
    [InlineData(48, 24, 2, 0)]
    [InlineData(10, 24, 0, 10)]
    [InlineData(0, 24, 0, 0)]
    public void 基準単位の数量を単位と端数に分ける(double baseQuantity, double conversion, double units, double remainder)
    {
        Assert.Equal(((decimal)units, (decimal)remainder), ProductUnit.Split((decimal)baseQuantity, (decimal)conversion));
    }

    [Fact]
    public void 換算数量が0以下の分割はできない()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ProductUnit.Split(10, 0));
    }
    [Fact]
    public void 受注と違う単位で出荷して残りは1ケースと14本になる()
    {
        var order = CaseOrder();

        // 2ケース（48本）の受注から、10本をバラで出荷する（1本 120円）。
        var slip = SalesSlip.Ship(
            "SL", order, new Dictionary<int, decimal> { [1] = 10 }, Day, RevenueRecognitionBasis.Shipment, 1,
            units: new Dictionary<int, ShipmentUnit> { [1] = new("本", 1, 120) });

        var shipped = slip.Lines[0];
        Assert.Equal(("本", 1m, 10m, 120m, 1_200m), (shipped.Unit, shipped.ConversionQuantity, shipped.BaseQuantity, shipped.UnitPrice, shipped.Amount));
        var line = order.Lines[0];
        Assert.Equal((10m, 38m), (line.ShippedQuantity, line.RemainingQuantity));
        Assert.Equal((1m, 14m), ProductUnit.Split(line.RemainingQuantity, line.ConversionQuantity));
        Assert.Equal(SalesOrderStatus.PartiallyShipped, order.Status);
    }

    [Fact]
    public void 違う単位で出荷しても受注残の全量を出荷すれば出荷済になる()
    {
        var order = CaseOrder();

        SalesSlip.Ship(
            "SL", order, new Dictionary<int, decimal> { [1] = 48 }, Day, RevenueRecognitionBasis.Shipment, 1,
            units: new Dictionary<int, ShipmentUnit> { [1] = new("本", 1, 120) });

        Assert.Equal((48m, 0m), (order.Lines[0].ShippedQuantity, order.Lines[0].RemainingQuantity));
        Assert.Equal(SalesOrderStatus.Shipped, order.Status);
    }

    [Fact]
    public void 受注と同じ単位を指定した場合は受注の金額を使う()
    {
        var order = CaseOrder();

        var slip = SalesSlip.Ship(
            "SL", order, new Dictionary<int, decimal> { [1] = 2 }, Day, RevenueRecognitionBasis.Shipment, 1,
            units: new Dictionary<int, ShipmentUnit> { [1] = new("ケース", 24, 2_880) });

        Assert.Equal(5_760m, slip.Lines[0].Amount);
    }

    [Fact]
    public void 受注残を超える違う単位の出荷はできない()
    {
        var order = CaseOrder();

        var error = Assert.Throws<DomainException>(() => SalesSlip.Ship(
            "SL", order, new Dictionary<int, decimal> { [1] = 49 }, Day, RevenueRecognitionBasis.Shipment, 1,
            units: new Dictionary<int, ShipmentUnit> { [1] = new("本", 1, 120) }));

        Assert.Contains("48本", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 割り切れない単価でも全量を違う単位で出荷すれば受注の金額になる()
    {
        // 1ケース（3箱入り）1,000円。3箱で出荷すると、箱の単価は 333.333… 円で割り切れない。
        var order = new SalesOrder();
        order.SetContents(1, Day, null, null,
            [new SalesOrderLineSpec(1, "商品", "ケース", 1, 1_000, TaxCategory.Standard, ConversionQuantity: 3, BaseUnit: "箱")]);

        var slip = SalesSlip.Ship(
            "SL", order, new Dictionary<int, decimal> { [1] = 3 }, Day, RevenueRecognitionBasis.Shipment, 1,
            units: new Dictionary<int, ShipmentUnit> { [1] = new("箱", 1, 333.333m) });

        Assert.Equal(1_000m, slip.AmountExcludingTax);
        // 数量×単価（999円）と合わないので、訂正しても金額を保つ。
        Assert.True(slip.Lines[0].IsAmountOverridden);
    }

    [Fact]
    public void 割り切れない単価の分割出荷は基準単位あたりの単価で計算し最後に1回だけ端数処理する()
    {
        var order = new SalesOrder();
        order.SetContents(1, Day, null, null,
            [new SalesOrderLineSpec(1, "商品", "ケース", 1, 1_000, TaxCategory.Standard, ConversionQuantity: 3, BaseUnit: "箱")]);

        // 2箱 = 1,000 × 2 ÷ 3 = 666.67 → 切り捨てで 666円（単価を 333.333 に丸めてから掛けると 666 だが、1箱ずつだと 333 + 333）。
        var slip = SalesSlip.Ship(
            "SL", order, new Dictionary<int, decimal> { [1] = 2 }, Day, RevenueRecognitionBasis.Shipment, 1,
            units: new Dictionary<int, ShipmentUnit> { [1] = new("箱", 1, 333.333m) });

        Assert.Equal(666m, slip.AmountExcludingTax);
    }

    [Fact]
    public void 金額を直した受注を違う単位で全量出荷しても直した金額になる()
    {
        var order = new SalesOrder();
        order.SetContents(1, Day, null, null,
            [new SalesOrderLineSpec(1, "緑茶", "ケース", 2, 14_400, TaxCategory.Reduced, Amount: 25_000, ConversionQuantity: 12, BaseUnit: "箱")]);

        var slip = SalesSlip.Ship(
            "SL", order, new Dictionary<int, decimal> { [1] = 24 }, Day, RevenueRecognitionBasis.Shipment, 1,
            units: new Dictionary<int, ShipmentUnit> { [1] = new("箱", 1, 1_200m) });

        Assert.Equal((25_000m, true), (slip.AmountExcludingTax, slip.Lines[0].IsAmountOverridden));
    }

    [Fact]
    public void 端数の出荷は受注残のすべてを出荷するときだけできる()
    {
        // 1本の受注から、パック（0.333本）で出荷する。
        var order = new SalesOrder();
        order.SetContents(1, Day, null, null, [new SalesOrderLineSpec(1, "商品", "本", 1, 300, TaxCategory.Standard)]);
        var pack = new Dictionary<int, ShipmentUnit> { [1] = new("パック", 0.333m, 99.9m) };
        SalesSlip.Ship("SL1", order, new Dictionary<int, decimal> { [1] = 1 }, Day, RevenueRecognitionBasis.Shipment, 1, units: pack);
        Assert.Equal(0.667m, order.Lines[0].RemainingQuantity);

        // 途中の端数は受け付けない。残りの 0.667本 は、そのまま出荷できる。
        Assert.Throws<DomainException>(() => SalesSlip.Ship(
            "SL2", order, new Dictionary<int, decimal> { [1] = 0.666m }, Day, RevenueRecognitionBasis.Shipment, 1));
        var rest = SalesSlip.Ship("SL3", order, new Dictionary<int, decimal> { [1] = 0.667m }, Day, RevenueRecognitionBasis.Shipment, 1);

        Assert.Equal(0.667m, rest.Lines[0].BaseQuantity);
        Assert.Equal(SalesOrderStatus.Shipped, order.Status);
    }

    [Fact]
    public void 受注残のすべてでも小数第6位以下の出荷数量は受け付けない()
    {
        // 残り 0.99999箱 は、ケース（2箱）では 0.499995 になり、伝票に保存できる桁を超える。
        var order = new SalesOrder();
        order.SetContents(1, Day, null, null, [new SalesOrderLineSpec(1, "商品", "箱", 1, 1_000, TaxCategory.Standard)]);
        SalesSlip.Ship(
            "SL1", order, new Dictionary<int, decimal> { [1] = 0.01m }, Day, RevenueRecognitionBasis.Shipment, 1,
            units: new Dictionary<int, ShipmentUnit> { [1] = new("本", 0.001m, 1m) });

        Assert.Throws<DomainException>(() => SalesSlip.Ship(
            "SL2", order, new Dictionary<int, decimal> { [1] = 0.499995m }, Day, RevenueRecognitionBasis.Shipment, 1,
            units: new Dictionary<int, ShipmentUnit> { [1] = new("ケース", 2, 2_000m) }));
        var rest = SalesSlip.Ship("SL3", order, new Dictionary<int, decimal> { [1] = 0.99999m }, Day, RevenueRecognitionBasis.Shipment, 1);

        Assert.Equal(0.99999m, rest.Lines[0].BaseQuantity);
    }

    [Fact]
    public void 端数で出荷した行は数量を変えなければ単価を訂正できる()
    {
        var order = new SalesOrder();
        order.SetContents(1, Day, null, null, [new SalesOrderLineSpec(1, "商品", "本", 1, 300, TaxCategory.Standard)]);
        SalesSlip.Ship(
            "SL1", order, new Dictionary<int, decimal> { [1] = 1 }, Day, RevenueRecognitionBasis.Shipment, 1,
            units: new Dictionary<int, ShipmentUnit> { [1] = new("パック", 0.333m, 99.9m) });
        var slip = SalesSlip.Ship("SL2", order, new Dictionary<int, decimal> { [1] = 0.667m }, Day, RevenueRecognitionBasis.Shipment, 1);
        slip.Post(Day, Journal);

        var (_, corrected) = slip.Correct(
            "SL3", "SL4", [new SlipLineCorrection(1, 0.667m, 400)], order, j => j.Reverse("JE2", Day, "訂正"), Journal);

        Assert.Equal((0.667m, 266m), (corrected.Lines[0].Quantity, corrected.AmountExcludingTax));
        Assert.Equal(0m, order.Lines[0].RemainingQuantity);
    }
}
