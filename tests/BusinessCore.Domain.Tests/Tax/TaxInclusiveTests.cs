using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Tests.Tax;

/// <summary>内税（税込単価）の計算・税抜金額の按分・請求単位の締めの調整額。</summary>
public class TaxInclusiveTests
{
    private const int Customer = 7;
    private static readonly DateOnly Day = new(2027, 1, 10);
    private static readonly DateOnly Closing = new(2027, 1, 31);
    private static readonly TaxRate Standard = TaxRateTable.Get(TaxCategory.Standard, Day);

    private static JournalEntry Journal(decimal amount)
        => JournalEntry.Create(JournalSourceType.Sales, "JE", Day, "テスト", [JournalLine.OfDebit(1, amount), JournalLine.OfCredit(2, amount)]);

    /// <summary>1行ずつの明細（数量1、課税の標準）を持つ受注を作る。</summary>
    private static SalesOrder Order(TaxCalculationUnit unit, RoundingMode rounding, params (decimal Price, bool Inclusive)[] lines)
    {
        var order = new SalesOrder();
        order.SetContents(
            Customer, Day, null, null,
            lines.Select(l => new SalesOrderLineSpec(1, "商品", "個", 1, l.Price, TaxCategory.Standard, IsTaxInclusive: l.Inclusive)).ToList(),
            new TradeSettings(unit, rounding, RoundingMode.Floor));
        return order;
    }

    /// <summary>受注の全行を出荷して計上した伝票。</summary>
    private static SalesSlip Posted(SalesOrder order)
    {
        var quantities = order.Lines.ToDictionary(l => l.LineNo, l => l.Quantity);
        var slip = SalesSlip.Ship("SL", order, quantities, Day, RevenueRecognitionBasis.Shipment, Customer);
        slip.Post(Day, s => Journal(s.AmountIncludingTax));
        return slip;
    }

    [Theory]
    [InlineData(TaxCalculationUnit.Invoice, 21, 21, 211)]   // 232円×10/110 = 21.09 を1回
    [InlineData(TaxCalculationUnit.Slip, 20, 20, 212)]      // 116円の10.54 を伝票ごとに10円
    [InlineData(TaxCalculationUnit.Line, 20, 20, 212)]      // 同じく行ごとに10円
    public void 内税だけの明細は_計算単位ごとに税込額から消費税を求める(TaxCalculationUnit unit, int tax, int included, int net)
    {
        IReadOnlyList<IReadOnlyList<TaxableLine>> slips = [[new(116m, Standard, true)], [new(116m, Standard, true)]];

        var summary = Assert.Single(TaxCalculator.Calculate(slips, unit, RoundingMode.Floor));

        Assert.Equal(232m, summary.InclusiveAmount);
        Assert.Equal(0m, summary.ExclusiveAmount);
        Assert.Equal(tax, summary.TaxAmount);
        Assert.Equal(included, summary.IncludedTax);
        Assert.Equal(net, summary.AmountExcludingTax);
        Assert.Equal(232m, summary.AmountIncludingTax);
    }

    [Fact]
    public void 外税と内税が混ざる税率は_合わせて1回だけ端数処理する()
    {
        // 外税105円の消費税は10.5、内税116円の消費税は10.545。合わせて21.045 を1回切り捨てて21円（別々なら10＋10＝20円）。
        var summary = Assert.Single(TaxCalculator.SummarizeByRate([new(105m, Standard), new(116m, Standard, true)], RoundingMode.Floor));

        Assert.Equal(105m, summary.ExclusiveAmount);
        Assert.Equal(116m, summary.InclusiveAmount);
        Assert.Equal(21m, summary.TaxAmount);
        Assert.Equal(10m, summary.IncludedTax);
        Assert.Equal(211m, summary.AmountExcludingTax);
        Assert.Equal(232m, summary.AmountIncludingTax);
    }

    [Theory]
    [InlineData(RoundingMode.Floor, 10)]
    [InlineData(RoundingMode.Ceiling, 11)]
    [InlineData(RoundingMode.HalfUp, 11)]
    public void 返品など負の内税は_金額の絶対値で端数処理して符号を戻す(RoundingMode rounding, int expected)
    {
        var summary = Assert.Single(TaxCalculator.SummarizeByRate([new(-116m, Standard, true)], rounding));

        Assert.Equal(-expected, summary.IncludedTax);
        Assert.Equal(-expected, summary.TaxAmount);
        Assert.Equal(-116m + expected, summary.AmountExcludingTax);
    }

    [Fact]
    public void 税額のない区分は_内税の指定があっても税抜と同じに扱う()
    {
        var summary = Assert.Single(TaxCalculator.SummarizeByRate(
            [new(1_000m, TaxRateTable.Get(TaxCategory.Exempt, Day), true)], RoundingMode.Floor));

        Assert.Equal(0m, summary.TaxAmount);
        Assert.Equal(1_000m, summary.AmountExcludingTax);
    }

    [Fact]
    public void 手入力の消費税は_内税だけの税率なら内税の消費税になり_混在なら全体の消費税になる()
    {
        var only = Assert.Single(SalesTax.Calculate(
            [new(1_100m, Standard, true)], new TradeSettings(TaxCalculationUnit.Slip, RoundingMode.Floor, RoundingMode.Floor),
            new Dictionary<TaxCategory, decimal> { [TaxCategory.Standard] = 99m }));

        Assert.Null(only.Error);
        Assert.Equal(99m, only.TaxAmount);
        Assert.Equal(99m, only.IncludedTax);
        Assert.Equal(1_001m, only.AmountExcludingTax);

        var mixed = Assert.Single(SalesTax.Calculate(
            [new(1_000m, Standard), new(1_100m, Standard, true)], new TradeSettings(TaxCalculationUnit.Slip, RoundingMode.Floor, RoundingMode.Floor),
            new Dictionary<TaxCategory, decimal> { [TaxCategory.Standard] = 201m }));

        Assert.Null(mixed.Error);
        Assert.Equal(201m, mixed.TaxAmount);
        Assert.Equal(100m, mixed.IncludedTax);
        Assert.Equal(2_000m, mixed.AmountExcludingTax);
    }

    [Fact]
    public void 手入力の消費税は_内税も含めた自動計算との差で確かめる()
    {
        var settings = new TradeSettings(TaxCalculationUnit.Slip, RoundingMode.Floor, RoundingMode.Floor);
        TaxableLine[] lines = [new(1_000m, Standard), new(1_100m, Standard, true)];

        // 自動計算は200円。明細2行なので、差は2円まで。
        Assert.Null(Assert.Single(SalesTax.Calculate(lines, settings, new Dictionary<TaxCategory, decimal> { [TaxCategory.Standard] = 202m })).Error);
        Assert.NotNull(Assert.Single(SalesTax.Calculate(lines, settings, new Dictionary<TaxCategory, decimal> { [TaxCategory.Standard] = 203m })).Error);
    }

    [Fact]
    public void 明細ごとの税抜金額は_税率ごとの合計が伝票の税抜金額に合うように最大の明細で調整する()
    {
        // 116円×3行（請求単位）：消費税は348×10/110＝31.6→31、税抜は317円。1行ずつ丸めると106×3＝318円になるので、先頭の行で1円引く。
        var order = Order(TaxCalculationUnit.Invoice, RoundingMode.Floor, (116m, true), (116m, true), (116m, true));

        Assert.Equal([105m, 106m, 106m], order.Lines.Select(l => l.NetAmount));
        Assert.Equal([116m, 116m, 116m], order.Lines.Select(l => l.Amount));

        var slip = Posted(order);

        Assert.Equal([105m, 106m, 106m], slip.Lines.Select(l => l.NetAmount));
        Assert.Equal(317m, slip.AmountExcludingTax);
        Assert.Equal(31m, slip.TaxAmount);
        Assert.Equal(348m, slip.AmountIncludingTax);
        Assert.Equal(slip.AmountExcludingTax, slip.Lines.Sum(l => l.NetAmount));
    }

    [Fact]
    public void 税抜金額の調整は_金額の絶対値が最大の明細で行い_外税の明細は金額のまま()
    {
        var order = Order(TaxCalculationUnit.Invoice, RoundingMode.Floor, (105m, false), (116m, true), (116m, true), (232m, true));

        // 内税 464円：消費税 42.18→42、税抜 422円。1行ずつは 106＋106＋211＝423円になるので、最大の232円の行で1円引く。外税の105円はそのまま。
        Assert.Equal([105m, 106m, 106m, 210m], order.Lines.Select(l => l.NetAmount));

        var tied = Order(TaxCalculationUnit.Invoice, RoundingMode.Floor, (116m, true), (116m, true), (116m, true));
        Assert.Equal(105m, tied.Lines[0].NetAmount);

        var largest = Order(TaxCalculationUnit.Invoice, RoundingMode.Floor, (116m, true), (116m, true), (118m, true));
        // 350円：消費税 31.8→31、税抜 319円。1行ずつは106＋106＋108＝320円になるので、最大の118円の行で1円引く。
        Assert.Equal([106m, 106m, 107m], largest.Lines.Select(l => l.NetAmount));
    }

    [Fact]
    public void 税込単価の伝票は_税率ごとの外税分と内税分を保存する()
    {
        var slip = Posted(Order(TaxCalculationUnit.Invoice, RoundingMode.Floor, (105m, false), (116m, true)));

        var row = Assert.Single(slip.Taxes);
        Assert.Equal(116m, row.InclusiveAmount);
        Assert.Equal(10m, row.IncludedTaxAmount);
        Assert.Equal(105m, row.ExclusiveAmount);
        Assert.Equal(211m, row.AmountExcludingTax);
        Assert.Equal(21m, row.TaxAmount);
        Assert.True(slip.Lines[1].IsTaxInclusive);
        Assert.False(slip.Lines[0].IsTaxInclusive);
    }

    [Fact]
    public void 赤伝は_基準と税抜金額と内税分の符号を反転して引き継ぐ()
    {
        var order = Order(TaxCalculationUnit.Invoice, RoundingMode.Floor, (116m, true));
        var slip = Posted(order);

        var red = slip.Reverse("RD", Day, order, j => j.Reverse("JE2", Day, "赤"));

        var line = Assert.Single(red.Lines);
        Assert.True(line.IsTaxInclusive);
        Assert.Equal(-116m, line.Amount);
        Assert.Equal(-106m, line.NetAmount);
        var row = Assert.Single(red.Taxes);
        Assert.Equal(-116m, row.InclusiveAmount);
        Assert.Equal(-10m, row.IncludedTaxAmount);
        Assert.Equal(-106m, row.AmountExcludingTax);
        Assert.Equal(-10m, row.TaxAmount);
    }

    [Fact]
    public void 訂正しても_単価の基準を引き継ぎ_税抜金額を決め直す()
    {
        var slip = SalesSlip.Direct(
            "SL", Customer, Customer, Day, TradeSettings.Default, [new SalesOrderLineSpec(1, "商品", "個", 1, 116, TaxCategory.Standard, IsTaxInclusive: true)]);
        slip.Post(Day, s => Journal(s.AmountIncludingTax));

        var (_, corrected) = slip.Correct(
            "RD", "SL2", [new SlipLineCorrection(1, 2, 116m, null)], null, j => j.Reverse("JE2", Day, "赤"), s => Journal(s.AmountIncludingTax));

        var line = Assert.Single(corrected.Lines);
        Assert.True(line.IsTaxInclusive);
        Assert.Equal(232m, line.Amount);
        Assert.Equal(211m, line.NetAmount);
        Assert.Equal(211m, corrected.AmountExcludingTax);
        Assert.Equal(21m, corrected.TaxAmount);
    }

    [Fact]
    public void 税込単価にできるのは課税の区分の明細だけ()
    {
        var order = new SalesOrder();
        var settings = TradeSettings.Default;

        foreach (var category in new[] { TaxCategory.Exempt, TaxCategory.ExportExempt, TaxCategory.OutOfScope })
        {
            Assert.Throws<DomainException>(() => order.SetContents(
                Customer, Day, null, null, [new SalesOrderLineSpec(1, "商品", "個", 1, 100, category, IsTaxInclusive: true)], settings));
        }

        Assert.Throws<DomainException>(() => order.SetContents(
            Customer, Day, null, null,
            [new SalesOrderLineSpec(null, "調整", "式", 1, 0, TaxCategory.Standard, LineBehavior.TaxAdjust, Amount: 10, IsTaxInclusive: true)], settings));
    }

    [Fact]
    public void 直接売上でも_非課税の区分と消費税調整の税込単価は受け付けない()
    {
        Assert.Throws<DomainException>(() => SalesSlip.Direct(
            "SL", Customer, Customer, Day, TradeSettings.Default,
            [new SalesOrderLineSpec(1, "商品", "個", 1, 100, TaxCategory.Exempt, IsTaxInclusive: true)]));
        Assert.Throws<DomainException>(() => SalesSlip.Direct(
            "SL", Customer, Customer, Day, TradeSettings.Default,
            [new SalesOrderLineSpec(null, "調整", "式", 1, 0, TaxCategory.Standard, LineBehavior.TaxAdjust, Amount: 10, IsTaxInclusive: true)]));

        var slip = SalesSlip.Direct(
            "SL", Customer, Customer, Day, TradeSettings.Default, [new SalesOrderLineSpec(1, "商品", "個", 1, 116, TaxCategory.Standard, IsTaxInclusive: true)]);
        Assert.Equal(106m, slip.AmountExcludingTax);
        Assert.Equal(10m, slip.TaxAmount);
    }

    [Fact]
    public void 請求単位の締めは_内税の消費税を請求書で計算し直して_差を内税分とそれ以外に分ける()
    {
        // 116円（税込）の伝票が2枚。伝票ごとは10円で合計20円、請求書で232円から計算すると21円。
        var slips = new List<SalesSlip>
        {
            Posted(Order(TaxCalculationUnit.Invoice, RoundingMode.Floor, (116m, true))),
            Posted(Order(TaxCalculationUnit.Invoice, RoundingMode.Floor, (116m, true))),
        };

        var summary = ClosingSummary.Calculate(0, slips, [], RoundingMode.Floor);

        Assert.Equal(211m, summary.SalesAmount);
        Assert.Equal(21m, summary.TaxAmount);
        Assert.Equal(1m, summary.TaxAdjustment);
        Assert.Equal(1m, summary.IncludedTaxAdjustment);
        Assert.Equal(232m, summary.BilledAmount - 0m);
        var tax = Assert.Single(summary.Taxes);
        Assert.Equal(232m, tax.InclusiveAmount);
        Assert.Equal(21m, tax.IncludedTaxAmount);
        Assert.Equal(0m, tax.ExclusiveAmount);

        (decimal Included, decimal Other)? received = null;
        var invoice = Invoice.Close(
            "IV", Customer, Closing, null, Closing.AddMonths(1), false, summary, slips, [],
            (included, other) =>
            {
                received = (included, other);
                return JournalEntry.Create(
                    JournalSourceType.ClosingAdjustment, "JE9", Closing, "調整", [JournalLine.OfDebit(1, included), JournalLine.OfCredit(2, included)]);
            });

        Assert.Equal((1m, 0m), received);
        Assert.Equal(1m, invoice.IncludedTaxAdjustment);
        Assert.NotNull(invoice.JournalEntry);
    }

    [Fact]
    public void 請求額が動く差は_内税分の差を除いた残りになる()
    {
        // 外税105円＋内税116円の伝票が2枚（伝票ごと：消費税21円、内税分10円）。請求書：S=210, G=232 → 消費税42円、内税分21円。
        var slips = new List<SalesSlip>
        {
            Posted(Order(TaxCalculationUnit.Invoice, RoundingMode.Floor, (105m, false), (116m, true))),
            Posted(Order(TaxCalculationUnit.Invoice, RoundingMode.Floor, (105m, false), (116m, true))),
        };

        var summary = ClosingSummary.Calculate(0, slips, [], RoundingMode.Floor);

        Assert.Equal(0m, summary.TaxAdjustment);
        Assert.Equal(1m, summary.IncludedTaxAdjustment);
        Assert.Equal(421m, summary.SalesAmount);
        Assert.Equal(42m, summary.TaxAmount);
        // 売上（税抜）が1円少なく、消費税の差は0円。請求額（税込）は伝票の合計464円より1円少ない463円。
        Assert.Equal(463m, summary.BilledAmount);
    }

    [Fact]
    public void 内税がない締めは今までと同じ結果で_調整の仕訳を作らない()
    {
        var slips = new List<SalesSlip> { Posted(Order(TaxCalculationUnit.Invoice, RoundingMode.Floor, (105m, false))) };

        var summary = ClosingSummary.Calculate(0, slips, [], RoundingMode.Floor);

        Assert.Equal(105m, summary.SalesAmount);
        Assert.Equal(10m, summary.TaxAmount);
        Assert.Equal(0m, summary.TaxAdjustment);
        Assert.Equal(0m, summary.IncludedTaxAdjustment);
    }

    [Fact]
    public void 訂正すると_手入力した消費税は引き継がず自動計算に戻す()
    {
        var slipUnit = new TradeSettings(TaxCalculationUnit.Slip, RoundingMode.Floor, RoundingMode.Floor);
        var slip = SalesSlip.Direct(
            "SL", Customer, Customer, Day, slipUnit,
            [
                new SalesOrderLineSpec(1, "標準", "個", 1, 1_000, TaxCategory.Standard),
                new SalesOrderLineSpec(2, "軽減", "個", 1, 1_000, TaxCategory.Reduced),
            ],
            enteredTax: new Dictionary<TaxCategory, decimal> { [TaxCategory.Standard] = 101m });
        slip.Post(Day, s => Journal(s.AmountIncludingTax));
        Assert.Equal(101m, slip.Taxes.Single(t => t.TaxCategory == TaxCategory.Standard).TaxAmount);

        // 軽減の行だけを直す。標準の行は変えないが、手入力は引き継がない。
        var (_, corrected) = slip.Correct(
            "RD", "SL2", [new SlipLineCorrection(1, 1, 1_000), new SlipLineCorrection(2, 2, 1_000)], null,
            j => j.Reverse("JE2", Day, "赤"), s => Journal(s.AmountIncludingTax));

        var standard = corrected.Taxes.Single(t => t.TaxCategory == TaxCategory.Standard);
        Assert.Equal(100m, standard.TaxAmount);
        Assert.False(standard.IsAdjusted);
    }

    [Fact]
    public void 範囲外の手入力は_エラーにして自動計算の値を使う()
    {
        var settings = new TradeSettings(TaxCalculationUnit.Slip, RoundingMode.Floor, RoundingMode.Floor);

        var line = Assert.Single(SalesTax.Calculate(
            [new(1_000m, Standard), new(1_100m, Standard, true)], settings,
            new Dictionary<TaxCategory, decimal> { [TaxCategory.Standard] = 210m }));

        Assert.NotNull(line.Error);
        Assert.Equal(200m, line.TaxAmount);
        Assert.Equal(100m, line.IncludedTax);
    }

    [Fact]
    public void 伝票単位の請求は_伝票の内税の金額と消費税をそのまま合計する()
    {
        var slips = new List<SalesSlip>
        {
            Posted(Order(TaxCalculationUnit.Slip, RoundingMode.Floor, (116m, true))),
            Posted(Order(TaxCalculationUnit.Slip, RoundingMode.Floor, (116m, true))),
        };

        var summary = ClosingSummary.Calculate(0, slips, [], RoundingMode.Floor);

        var tax = Assert.Single(summary.Taxes);
        Assert.Equal(232m, tax.InclusiveAmount);
        Assert.Equal(20m, tax.IncludedTaxAmount);
        Assert.Equal(212m, summary.SalesAmount);
        Assert.Equal(0m, summary.TaxAdjustment);
        Assert.Equal(0m, summary.IncludedTaxAdjustment);
    }
}
