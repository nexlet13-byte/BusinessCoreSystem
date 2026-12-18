using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Tests.Sales;

/// <summary>出荷・直接売上・計上・赤伝・訂正・出荷取消の、してはいけない操作の入力チェック。</summary>
public class SalesSlipGuardTests
{
    private static readonly DateOnly Day = new(2027, 1, 10);

    private static JournalEntry Journal(SalesSlip slip)
        => JournalEntry.Create(JournalSourceType.Sales, "JE", slip.SalesDate ?? Day, "売上",
            [
                JournalLine.OfDebit(1, slip.AmountIncludingTax),
                JournalLine.OfCredit(2, slip.AmountExcludingTax),
                JournalLine.OfCredit(3, slip.TaxAmount),
            ]);

    private static SalesOrder Order(decimal quantity = 10)
    {
        var order = new SalesOrder();
        order.SetContents(1, Day, null, null, [new SalesOrderLineSpec(1, "商品", "個", quantity, 100, TaxCategory.Standard)]);
        return order;
    }

    private static SalesSlip Ship(SalesOrder order, decimal quantity = 10, RevenueRecognitionBasis basis = RevenueRecognitionBasis.Shipment)
        => SalesSlip.Ship("SL1", order, new Dictionary<int, decimal> { [1] = quantity }, Day, basis, 1);

    private static (SalesOrder Order, SalesSlip Slip) Posted()
    {
        var order = Order();
        var slip = Ship(order);
        slip.Post(Day, Journal);
        return (order, slip);
    }

    private static SalesOrderLineSpec Item(decimal quantity = 1, decimal price = 100, decimal? amount = null)
        => new(1, "商品", "個", quantity, price, TaxCategory.Standard, Amount: amount);

    [Fact]
    public void 出荷の日付と数量の入力を確かめる()
    {
        var order = Order();
        var one = new Dictionary<int, decimal> { [1] = 1 };
        var none = new Dictionary<int, decimal> { [1] = 0 };
        var missing = new Dictionary<int, decimal> { [9] = 1 };

        Assert.Throws<DomainException>(() => SalesSlip.Ship("S", order, one, Day.AddDays(-1), RevenueRecognitionBasis.Shipment, 1));
        Assert.Throws<DomainException>(() => SalesSlip.Ship("S", order, one, Day, RevenueRecognitionBasis.Shipment, 1, deliveryDate: Day.AddDays(-1)));
        Assert.Throws<DomainException>(() => SalesSlip.Ship("S", order, one, Day, RevenueRecognitionBasis.Shipment, 1, issueDate: Day.AddDays(-1)));
        Assert.Throws<DomainException>(() => SalesSlip.Ship("S", order, none, Day, RevenueRecognitionBasis.Shipment, 1));
        Assert.Throws<DomainException>(() => SalesSlip.Ship("S", order, missing, Day, RevenueRecognitionBasis.Shipment, 1));
        Assert.Throws<ArgumentNullException>(() => SalesSlip.Ship("S", null!, one, Day, RevenueRecognitionBasis.Shipment, 1));
        Assert.Throws<ArgumentNullException>(() => SalesSlip.Ship("S", order, null!, Day, RevenueRecognitionBasis.Shipment, 1));
    }

    [Fact]
    public void 手入力した消費税が計算できない場合は出荷できない()
    {
        var order = new SalesOrder();
        order.SetContents(1, Day, null, null, [new SalesOrderLineSpec(1, "商品", "個", 10, 100, TaxCategory.Standard)],
            TradeSettings.Default with { TaxUnit = TaxCalculationUnit.Slip });

        // 1,000円の10%は100円。大きくかけ離れた税額は受け付けない。
        Assert.Throws<DomainException>(() => SalesSlip.Ship(
            "S", order, new Dictionary<int, decimal> { [1] = 10 }, Day, RevenueRecognitionBasis.Shipment, 1,
            enteredTax: new Dictionary<TaxCategory, decimal> { [TaxCategory.Standard] = 5_000 }));
    }

    [Fact]
    public void 請求日を変えられない場面()
    {
        var (_, slip) = Posted();

        // 計上日より前にはできない。
        Assert.Throws<DomainException>(() => slip.ChangeBillingDate(Day.AddDays(-1)));
        slip.ChangeBillingDate(Day.AddDays(20));
        Assert.Equal(Day.AddDays(20), slip.BillingDate);

        // 未計上の伝票。
        var waiting = Ship(Order());
        Assert.Throws<DomainException>(() => waiting.ChangeBillingDate(Day));

        // 赤伝と、赤伝で取り消された伝票。
        var order = Order();
        var original = Ship(order);
        original.Post(Day, Journal);
        var red = original.Reverse("SL2", Day, order, j => j.Reverse("JE2", Day, "赤"));
        Assert.Throws<DomainException>(() => original.ChangeBillingDate(Day));
        Assert.Throws<DomainException>(() => red.ChangeBillingDate(Day));
    }

    [Fact]
    public void 計上できない場面()
    {
        var (_, posted) = Posted();
        Assert.Throws<DomainException>(() => posted.Post(Day, Journal));
        Assert.Throws<ArgumentNullException>(() => Ship(Order()).Post(Day, null!));

        // 検収基準は、出荷日より前の検収日にできない。
        var acceptance = Ship(Order(), basis: RevenueRecognitionBasis.Acceptance);
        Assert.Throws<DomainException>(() => acceptance.Post(Day.AddDays(-1), Journal));
        acceptance.Post(Day.AddDays(3), Journal);

        // 出荷基準は、決まった日付以外では計上できない。
        var shipment = Ship(Order());
        Assert.Throws<DomainException>(() => shipment.Post(Day.AddDays(1), Journal));
    }

    [Fact]
    public void 赤伝にできない場面()
    {
        var order = Order();
        var slip = Ship(order);
        Assert.Throws<ArgumentNullException>(() => slip.Reverse("R", Day, order, null!));

        // 未計上の伝票は赤伝にできない。
        Assert.Throws<DomainException>(() => slip.Reverse("R", Day, order, j => j));

        slip.Post(Day, Journal);
        Assert.Throws<DomainException>(() => slip.Reverse("R", Day.AddDays(-1), order, j => j));
    }

    [Fact]
    public void 出荷の取消ができない場面()
    {
        var (order, posted) = Posted();
        Assert.Throws<DomainException>(() => posted.CancelShipment(order));

        var waitingOrder = Order();
        var waiting = Ship(waitingOrder);
        waiting.CancelShipment(waitingOrder);
        Assert.Equal(SalesSlipStatus.Cancelled, waiting.Status);
        Assert.Throws<DomainException>(() => waiting.CancelShipment(waitingOrder));
    }

    [Fact]
    public void 直接売上の入力を確かめる()
    {
        var settings = TradeSettings.Default;
        Assert.Throws<DomainException>(() => SalesSlip.Direct("D", 1, 1, Day, settings, []));
        Assert.Throws<DomainException>(() => SalesSlip.Direct("D", 1, 1, Day, settings, Enumerable.Repeat(Item(), SalesOrder.MaxLines + 1).ToList()));
        Assert.Throws<ArgumentNullException>(() => SalesSlip.Direct("D", 1, 1, Day, null!, [Item()]));
        Assert.Throws<ArgumentNullException>(() => SalesSlip.Direct("D", 1, 1, Day, settings, null!));

        // 数量・単価・金額の範囲。
        Assert.Throws<DomainException>(() => SalesSlip.Direct("D", 1, 1, Day, settings, [Item(quantity: 0)]));
        Assert.Throws<DomainException>(() => SalesSlip.Direct("D", 1, 1, Day, settings, [Item(price: -1)]));
        Assert.Throws<DomainException>(() => SalesSlip.Direct("D", 1, 1, Day, settings, [Item(amount: -1)]));

        // 保存できる桁を超える値。
        Assert.Throws<DomainException>(() => SalesSlip.Direct("D", 1, 1, Day, settings, [Item(quantity: 1.000001m)]));
        Assert.Throws<DomainException>(() => SalesSlip.Direct("D", 1, 1, Day, settings, [Item(price: 1.0001m)]));
        Assert.Throws<DomainException>(() => SalesSlip.Direct("D", 1, 1, Day, settings, [Item(amount: 100.5m)]));

        // 消費税調整は課税の税区分だけ。
        Assert.Throws<DomainException>(() => SalesSlip.Direct("D", 1, 1, Day, settings,
            [new SalesOrderLineSpec(null, "調整", "式", 1, 0, TaxCategory.Exempt, LineBehavior.TaxAdjust, "消費税調整", 10)]));
    }

    [Fact]
    public void 訂正できない入力()
    {
        var (order, slip) = Posted();
        Journal(slip);
        JournalEntry Reverse(JournalEntry j) => j.Reverse("JE2", Day, "訂正");

        // 入力のない行・負の数量・桁の多い数量・すべて削除・変更なし。
        Assert.Throws<DomainException>(() => slip.Correct("R", "C", [], order, Reverse, Journal));
        Assert.Throws<DomainException>(() => slip.Correct("R", "C", [new SlipLineCorrection(1, -1, 100)], order, Reverse, Journal));
        Assert.Throws<DomainException>(() => slip.Correct("R", "C", [new SlipLineCorrection(1, 1.234m, 100)], order, Reverse, Journal));
        Assert.Throws<DomainException>(() => slip.Correct("R", "C", [new SlipLineCorrection(1, 0, 100)], order, Reverse, Journal));
        Assert.Throws<DomainException>(() => slip.Correct("R", "C", [new SlipLineCorrection(1, 10, 100)], order, Reverse, Journal));
        Assert.Throws<ArgumentNullException>(() => slip.Correct("R", "C", null!, order, Reverse, Journal));

        // 受注した数量を超える訂正。
        Assert.Throws<DomainException>(() => slip.Correct("R", "C", [new SlipLineCorrection(1, 11, 100)], order, Reverse, Journal));
    }

    [Fact]
    public void 請求日の指定と受注と違う単位での出荷()
    {
        var order = Order(30);
        var slip = SalesSlip.Ship(
            "SL", order, new Dictionary<int, decimal> { [1] = 5 }, Day, RevenueRecognitionBasis.Shipment, 1,
            note: "  備考  ", billingDate: Day.AddDays(30),
            units: new Dictionary<int, ShipmentUnit> { [1] = new ShipmentUnit("箱", 5, 450) });
        Assert.Equal("備考", slip.Note);
        Assert.Equal(Day.AddDays(30), slip.BillingDate);
        Assert.Equal("箱", slip.Lines[0].Unit);
        Assert.Equal(25m, slip.Lines[0].BaseQuantity);
    }
}
