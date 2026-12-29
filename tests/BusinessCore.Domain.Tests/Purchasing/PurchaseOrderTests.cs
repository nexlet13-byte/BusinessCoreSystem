using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Purchasing;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Tests.Purchasing;

public class PurchaseOrderTests
{
    private static readonly DateOnly OrderDate = new(2027, 1, 10);

    private static readonly TradeSettings Floor = new(TaxCalculationUnit.Slip, RoundingMode.Floor, RoundingMode.Floor);

    private static PurchaseOrderLineSpec Line(
        decimal quantity = 10, decimal unitPrice = 100, int productId = 1, decimal conversion = 1, TaxCategory tax = TaxCategory.Standard)
        => new(productId, "商品", conversion == 1 ? "個" : "ケース", "個", conversion, quantity, unitPrice, tax);

    private static PurchaseOrder Order(params PurchaseOrderLineSpec[] lines)
    {
        var order = new PurchaseOrder();
        order.SetContents(1, 2, OrderDate, null, null, lines, Floor);
        return order;
    }

    [Fact]
    public void 明細の金額は設定の端数処理で円にして合計する()
    {
        // 3.5 × 105.5 = 369.25。切り捨てなら 369、四捨五入でも 369、切り上げなら 370。
        var floor = Order(Line(3.5m, 105.5m), Line(2, 1_000));
        Assert.Equal(369m, floor.Lines[0].Amount);
        Assert.Equal(2_369m, floor.AmountExcludingTax);
        Assert.Equal([1, 2], floor.Lines.Select(l => l.LineNo));

        var ceiling = new PurchaseOrder();
        ceiling.SetContents(1, 2, OrderDate, null, null, [Line(3.5m, 105.5m)], new TradeSettings(TaxCalculationUnit.Slip, RoundingMode.Floor, RoundingMode.Ceiling));
        Assert.Equal(370m, ceiling.Lines[0].Amount);
        Assert.Equal(RoundingMode.Ceiling, ceiling.AmountRounding);
    }

    [Fact]
    public void 基準単位の数量は数量に換算数量を掛けた値で_発注残は発注数のまま()
    {
        var line = Order(Line(3, 1_000, conversion: 12)).Lines[0];

        Assert.Equal(36m, line.BaseQuantity);
        Assert.Equal(36m, line.RemainingQuantity);
        Assert.Equal("ケース", line.Unit);
        Assert.Equal("個", line.BaseUnit);
    }

    [Fact]
    public void 消費税は伝票ごとに税率ごと1回だけ端数処理する()
    {
        // 標準 333円×3行＝999円 → 99.9円。明細ごとに丸めると 33×3＝99、伝票で丸めて 99（切り捨て）。軽減 101円 → 8.08円。
        var order = Order(Line(1, 333), Line(1, 333), Line(1, 333), Line(1, 101, tax: TaxCategory.Reduced));

        var tax = order.CalculateTax();

        Assert.Equal(99m, tax.Single(t => t.TaxRate.Category == TaxCategory.Standard).TaxAmount);
        Assert.Equal(8m, tax.Single(t => t.TaxRate.Category == TaxCategory.Reduced).TaxAmount);
        Assert.Equal(TaxCalculationUnit.Slip, order.Settings.TaxUnit);
    }

    [Fact]
    public void 消費税の端数処理は発注した時点の設定を使い_切り上げなら円未満を切り上げる()
    {
        var order = new PurchaseOrder();
        order.SetContents(1, 2, OrderDate, null, null, [Line(1, 999)], new TradeSettings(TaxCalculationUnit.Slip, RoundingMode.Ceiling, RoundingMode.Floor));

        // 999 × 10% = 99.9 → 切り上げ 100。
        Assert.Equal(100m, order.CalculateTax().Single().TaxAmount);
    }

    [Fact]
    public void 非課税と不課税の行は消費税0円になる()
    {
        var order = Order(Line(1, 500, tax: TaxCategory.Exempt), Line(1, 300, tax: TaxCategory.OutOfScope));

        Assert.All(order.CalculateTax(), t => Assert.Equal(0m, t.TaxAmount));
        Assert.Equal(800m, order.AmountExcludingTax);
    }

    [Fact]
    public void 明細を減らして変更すると余った行は削除され_増やすと行番号が続く()
    {
        var order = Order(Line(), Line(), Line());

        order.SetContents(1, 2, OrderDate, null, null, [Line(5)], Floor);
        Assert.Equal(5m, Assert.Single(order.Lines).Quantity);

        order.SetContents(1, 2, OrderDate, null, null, [Line(1), Line(2), Line(3)], Floor);
        Assert.Equal([1, 2, 3], order.Lines.Select(l => l.LineNo));
        Assert.Equal([1m, 2m, 3m], order.Lines.Select(l => l.Quantity));
    }

    [Fact]
    public void 仕入先と倉庫と日付と備考を設定し_備考の空白は取り除く()
    {
        var order = new PurchaseOrder();
        order.SetContents(7, 9, OrderDate, new DateOnly(2027, 1, 20), "  至急  ", [Line()], Floor);

        Assert.Equal(7, order.SupplierId);
        Assert.Equal(9, order.WarehouseId);
        Assert.Equal(new DateOnly(2027, 1, 20), order.ExpectedDate);
        Assert.Equal("至急", order.Note);
        Assert.Equal(PurchaseOrderStatus.Ordered, order.Status);

        order.SetContents(7, 9, OrderDate, OrderDate, "   ", [Line()], Floor);
        Assert.Null(order.Note);
        Assert.Equal(OrderDate, order.ExpectedDate);
    }

    [Fact]
    public void 取り消すと状態が取消になり_以後の変更と取消はできない()
    {
        var order = Order(Line());

        order.Cancel();

        Assert.Equal(PurchaseOrderStatus.Cancelled, order.Status);
        Assert.False(order.CanModify);
        Assert.Contains("取消", Assert.Throws<DomainException>(order.Cancel).Message, StringComparison.Ordinal);
        Assert.Contains("変更", Assert.Throws<DomainException>(() => order.SetContents(1, 2, OrderDate, null, null, [Line()], Floor)).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, 100, 1, "数量は0より大きい")]
    [InlineData(-1, 100, 1, "数量は0より大きい")]
    [InlineData(1.005, 100, 1, "数量は小数第2位まで")]
    [InlineData(1, -1, 1, "単価は0以上")]
    [InlineData(1, 1.0005, 1, "単価は小数第3位まで")]
    [InlineData(1, 100, 0, "換算数量")]
    [InlineData(1, 100, 1000000, "換算数量")]
    [InlineData(1, 100, 0.0005, "換算数量")]
    public void 明細の数量_単価_換算数量が正しくないと断り_行番号を示す(double quantity, double price, double conversion, string message)
    {
        var order = new PurchaseOrder();

        var error = Assert.Throws<DomainException>(() => order.SetContents(
            1, 2, OrderDate, null, null, [Line(), Line((decimal)quantity, (decimal)price, conversion: (decimal)conversion)], Floor));

        Assert.Contains("2行目", error.Message, StringComparison.Ordinal);
        Assert.Contains(message, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(TaxCategory.ExportExempt)]
    public void 仕入に使えない税区分は断る(TaxCategory category)
    {
        var order = new PurchaseOrder();

        var error = Assert.Throws<DomainException>(() => order.SetContents(1, 2, OrderDate, null, null, [Line(tax: category)], Floor));

        Assert.Contains("税区分", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 明細がない_51行以上_納期が発注日より前は断る()
    {
        var order = new PurchaseOrder();

        Assert.Contains("1行以上", Assert.Throws<DomainException>(() => order.SetContents(1, 2, OrderDate, null, null, [], Floor)).Message, StringComparison.Ordinal);
        Assert.Contains("50行まで", Assert.Throws<DomainException>(() => order.SetContents(1, 2, OrderDate, null, null, Enumerable.Repeat(Line(), 51).ToList(), Floor)).Message, StringComparison.Ordinal);
        Assert.Contains("納期", Assert.Throws<DomainException>(() => order.SetContents(1, 2, OrderDate, OrderDate.AddDays(-1), null, [Line()], Floor)).Message, StringComparison.Ordinal);
        // ちょうど50行は通る。
        order.SetContents(1, 2, OrderDate, null, null, Enumerable.Repeat(Line(), 50).ToList(), Floor);
        Assert.Equal(50, order.Lines.Count);
    }

    private static PurchaseOrder TwoLineOrder()
    {
        var order = Order(Line(10, 100, productId: 1), Line(5, 100, productId: 2));
        order.Lines[0].Id = 11;
        order.Lines[1].Id = 12;
        return order;
    }

    [Fact]
    public void 入荷を足すと_発注残が減り_状態が一部入荷_入荷完了へ進み_戻すと元に戻る()
    {
        var order = TwoLineOrder();

        order.RecordReceipts(new Dictionary<int, decimal> { [11] = 4 });
        Assert.Equal(PurchaseOrderStatus.PartiallyReceived, order.Status);
        Assert.Equal([6m, 5m], order.Lines.Select(l => l.RemainingQuantity));
        Assert.False(order.CanModify);
        Assert.True(order.CanReceive);

        order.RecordReceipts(new Dictionary<int, decimal> { [11] = 6, [12] = 5 });
        Assert.Equal(PurchaseOrderStatus.Received, order.Status);
        Assert.False(order.CanReceive);
        Assert.Throws<DomainException>(() => order.RecordReceipts(new Dictionary<int, decimal> { [11] = 1 }));

        order.RevertReceipts(new Dictionary<int, decimal> { [11] = 6, [12] = 5 });
        Assert.Equal(PurchaseOrderStatus.PartiallyReceived, order.Status);
        order.RevertReceipts(new Dictionary<int, decimal> { [11] = 4 });
        Assert.Equal(PurchaseOrderStatus.Ordered, order.Status);
        Assert.True(order.CanModify);
    }

    [Fact]
    public void 発注残を超える入荷と_入荷した数量より多い戻しは断る_断った入荷は何も足さない()
    {
        var order = TwoLineOrder();

        Assert.Contains("発注残", Assert.Throws<DomainException>(() => order.RecordReceipts(new Dictionary<int, decimal> { [11] = 10.00001m })).Message, StringComparison.Ordinal);
        Assert.Throws<DomainException>(() => order.RevertReceipts(new Dictionary<int, decimal> { [11] = 1 }));
        Assert.Equal(PurchaseOrderStatus.Ordered, order.Status);
    }

    [Fact]
    public void 打ち切りは一部入荷のときだけでき_打ち切ると入荷できず_戻しても打ち切りのまま()
    {
        var order = TwoLineOrder();
        Assert.Throws<DomainException>(order.Close);

        order.RecordReceipts(new Dictionary<int, decimal> { [11] = 4 });
        order.Close();
        Assert.Equal(PurchaseOrderStatus.Closed, order.Status);
        Assert.False(order.CanReceive);
        Assert.Throws<DomainException>(order.Close);
        Assert.Throws<DomainException>(() => order.RecordReceipts(new Dictionary<int, decimal> { [11] = 1 }));
        order.RevertReceipts(new Dictionary<int, decimal> { [11] = 4 });
        Assert.Equal(PurchaseOrderStatus.Closed, order.Status);
    }

    [Fact]
    public void 入荷が始まった発注は_変更も取消もできない()
    {
        var order = TwoLineOrder();
        order.RecordReceipts(new Dictionary<int, decimal> { [11] = 1 });

        Assert.Contains("入荷が始まった", Assert.Throws<DomainException>(order.Cancel).Message, StringComparison.Ordinal);
        Assert.Throws<DomainException>(() => order.SetContents(1, 2, OrderDate, null, null, [Line()], Floor));
    }

    [Fact]
    public void 仕入単価は登録がなければ原価単価に換算数量を掛ける()
    {
        var unit = new ProductUnit { ConversionQuantity = 12 };
        Assert.Equal(1_200.6m, unit.PurchasePriceFor(100.05m));

        unit.PurchasePrice = 1_000m;
        Assert.Equal(1_000m, unit.PurchasePriceFor(100.05m));

        // 小数第4位は四捨五入（0.5 は切り上げ）。
        Assert.Equal(0.001m, new ProductUnit { ConversionQuantity = 1 }.PurchasePriceFor(0.0005m));
    }
}
