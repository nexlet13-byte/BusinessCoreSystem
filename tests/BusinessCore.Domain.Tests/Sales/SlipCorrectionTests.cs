using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Tests.Sales;

public class SlipCorrectionTests
{
    private static readonly DateOnly Day = new(2027, 1, 10);
    private static readonly DateOnly Closing = new(2027, 1, 31);

    private static JournalEntry Journal(SalesSlip slip)
        => JournalEntry.Create(JournalSourceType.Sales, "JE", Day, "売上",
            [
                JournalLine.OfDebit(1, slip.AmountIncludingTax),
                JournalLine.OfCredit(2, slip.AmountExcludingTax),
                JournalLine.OfCredit(3, slip.TaxAmount),
            ]);

    private static JournalEntry Reversed(JournalEntry journal) => journal.Reverse("JE2", Day, "訂正");

    /// <summary>受注（10個×100円）から全量を出荷して計上する。</summary>
    private static (SalesOrder Order, SalesSlip Slip) Posted(DateOnly? billingDate = null)
    {
        var order = new SalesOrder();
        order.SetContents(1, Day, null, null, [new SalesOrderLineSpec(1, "商品", "個", 10, 100, TaxCategory.Standard)]);
        var slip = SalesSlip.Ship(
            "SL1", order, new Dictionary<int, decimal> { [1] = 10 }, Day, RevenueRecognitionBasis.Shipment, 1,
            billingDate: billingDate);
        slip.Post(Day, Journal);
        return (order, slip);
    }

    private static SalesSlip Direct(TaxCalculationUnit unit, params SalesOrderLineSpec[] lines)
    {
        var slip = SalesSlip.Direct("SL", 1, 1, Day, TradeSettings.Default with { TaxUnit = unit }, lines);
        slip.Post(Day, Journal);
        return slip;
    }

    private static SalesOrderLineSpec Adjust(LineBehavior behavior, decimal amount, TaxCategory tax = TaxCategory.Standard)
        => new(null, "調整", "式", 1, 0, tax, behavior, "調整", amount, "SL000001");

    [Fact]
    public void 請求前の訂正は赤伝と訂正後の伝票を元の計上日で作る()
    {
        var (order, slip) = Posted();

        var (red, corrected) = slip.Correct("SL2", "SL3", [new SlipLineCorrection(1, 8, 100)], order, Reversed, Journal);

        Assert.Equal(SalesSlipStatus.Reversed, slip.Status);
        Assert.Equal((-1000m, -100m, Day), (red.AmountExcludingTax, red.TaxAmount, red.SalesDate!.Value));
        Assert.Equal((800m, 80m, Day), (corrected.AmountExcludingTax, corrected.TaxAmount, corrected.SalesDate!.Value));
        Assert.Equal(SalesSlipStatus.Posted, corrected.Status);
        Assert.Equal(880m, corrected.JournalEntry!.TotalDebit);
        // 受注の出荷済数量は訂正後の数量になる。
        Assert.Equal(8m, order.Lines[0].ShippedQuantity);
        Assert.Equal(SalesOrderStatus.PartiallyShipped, order.Status);
    }

    [Fact]
    public void 受注残を超える数量には訂正できない()
    {
        var (order, slip) = Posted();

        Assert.Throws<DomainException>(
            () => slip.Correct("SL2", "SL3", [new SlipLineCorrection(1, 11, 100)], order, Reversed, Journal));

        // 失敗しても、元の伝票と受注の状態は変わらない。
        Assert.Equal(SalesSlipStatus.Posted, slip.Status);
        Assert.Equal(10m, order.Lines.Single().ShippedQuantity);
    }

    [Fact]
    public void 重複した行番号や元にない行番号の訂正は受け付けない()
    {
        var (order, slip) = Posted();

        Assert.Throws<DomainException>(() => slip.Correct(
            "SL2", "SL3", [new SlipLineCorrection(1, 9, 100), new SlipLineCorrection(1, 8, 100)], order, Reversed, Journal));
        Assert.Throws<DomainException>(() => slip.Correct(
            "SL2", "SL3", [new SlipLineCorrection(1, 9, 100), new SlipLineCorrection(2, 1, 100)], order, Reversed, Journal));
        Assert.Equal(SalesSlipStatus.Posted, slip.Status);
    }

    [Fact]
    public void 円未満の金額や桁の多い単価に訂正できない()
    {
        var (order, slip) = Posted();

        Assert.Throws<DomainException>(() => slip.Correct("SL2", "SL3", [new SlipLineCorrection(1, 9, 100, 900.04m)], order, Reversed, Journal));
        Assert.Throws<DomainException>(() => slip.Correct("SL2", "SL3", [new SlipLineCorrection(1, 9, 99.1234m)], order, Reversed, Journal));
        Assert.Equal(SalesSlipStatus.Posted, slip.Status);
    }

    [Fact]
    public void 変更がない訂正や全行の削除はできない()
    {
        var (order, slip) = Posted();

        Assert.Throws<DomainException>(
            () => slip.Correct("SL2", "SL3", [new SlipLineCorrection(1, 10, 100)], order, Reversed, Journal));
        Assert.Throws<DomainException>(
            () => slip.Correct("SL2", "SL3", [new SlipLineCorrection(1, 0, 100)], order, Reversed, Journal));
        Assert.Equal(SalesSlipStatus.Posted, slip.Status);
    }

    [Fact]
    public void 請求済みの伝票は訂正できない()
    {
        var (order, slip) = Posted();
        Invoice.Close(
            "IV", 1, Closing, null, Closing.AddMonths(1), false,
            ClosingSummary.Calculate(0, [slip], [], RoundingMode.Floor), [slip], [], (_, _) => Journal(slip));

        Assert.False(slip.CanCorrect);
        Assert.Throws<DomainException>(
            () => slip.Correct("SL2", "SL3", [new SlipLineCorrection(1, 8, 100)], order, Reversed, Journal));
    }

    [Fact]
    public void 請求日が先の伝票を打ち消す赤伝は同じ請求日になる()
    {
        var later = new DateOnly(2027, 2, 28);
        var (order, slip) = Posted(billingDate: later);

        var red = slip.Reverse("SL2", Day, order, Reversed);

        // 赤伝だけが先の締めに入らないようにする。
        Assert.Equal(later, red.BillingDate);
    }

    [Fact]
    public void 金額調整はプラスマイナスの金額に消費税を計算する()
    {
        var slip = Direct(TaxCalculationUnit.Slip, Adjust(LineBehavior.AmountAdjust, -300));

        Assert.Equal((-300m, -30m), (slip.AmountExcludingTax, slip.TaxAmount));
        Assert.Equal("SL000001", slip.Lines[0].RelatedSlipNumber);
    }

    [Theory]
    [InlineData(TaxCalculationUnit.Slip)]
    [InlineData(TaxCalculationUnit.Invoice)]
    public void 消費税調整は消費税だけを加減し請求書にもそのまま載る(TaxCalculationUnit unit)
    {
        var slip = Direct(unit, Adjust(LineBehavior.TaxAdjust, -2));

        var summary = ClosingSummary.Calculate(0, [slip], [], RoundingMode.Floor);

        Assert.Equal((0m, -2m), (slip.AmountExcludingTax, slip.TaxAmount));
        Assert.Equal(-2m, slip.Taxes[0].AdjustmentAmount);
        Assert.Equal((0m, -2m, 0m), (summary.SalesAmount, summary.TaxAmount, summary.TaxAdjustment));

        var red = slip.Reverse("SL2", Day, order: null, Reversed);
        Assert.Equal((2m, 2m), (red.TaxAmount, red.Lines[0].TaxDelta * 1));
    }

    [Fact]
    public void 請求単位の端数調整は消費税調整の額を打ち消さない()
    {
        // 15円の伝票3枚（伝票上の税は各1円）と、消費税調整 +5円。
        var slips = Enumerable.Range(0, 3)
            .Select(_ => Direct(TaxCalculationUnit.Invoice, new SalesOrderLineSpec(1, "商品", "個", 1, 15, TaxCategory.Standard)))
            .Append(Direct(TaxCalculationUnit.Invoice, Adjust(LineBehavior.TaxAdjust, 5)))
            .ToList();

        var summary = ClosingSummary.Calculate(0, slips, [], RoundingMode.Floor);

        Assert.Equal((45m, 9m, 1m), (summary.SalesAmount, summary.TaxAmount, summary.TaxAdjustment));
    }

    [Fact]
    public void 調整の行は金額が必要で非課税の消費税調整はできない()
    {
        Assert.Throws<DomainException>(() => Direct(TaxCalculationUnit.Slip, Adjust(LineBehavior.AmountAdjust, 0)));
        Assert.Throws<DomainException>(
            () => Direct(TaxCalculationUnit.Slip, Adjust(LineBehavior.TaxAdjust, 1, TaxCategory.Exempt)));
    }
}
