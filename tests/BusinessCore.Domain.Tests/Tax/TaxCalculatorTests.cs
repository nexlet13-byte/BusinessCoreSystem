using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Tests.Tax;

public class TaxCalculatorTests
{
    private static readonly DateOnly Today = new(2026, 11, 29);
    private static readonly TaxRate Standard = TaxRateTable.Get(TaxCategory.Standard, Today);
    private static readonly TaxRate Reduced = TaxRateTable.Get(TaxCategory.Reduced, Today);

    [Fact]
    public void 端数処理は税率ごとに1回だけ行う_明細ごとに丸めた合計とは一致しない()
    {
        // 105円×3明細（10%）。明細ごとに切り捨てると 10円×3 = 30円、
        // 適格請求書のルール（税率ごとに合計してから1回だけ端数処理）では 315円×10% = 31.5 → 31円。
        var lines = Enumerable.Repeat(new TaxableLine(105m, Standard), 3);

        var summary = TaxCalculator.SummarizeByRate(lines, RoundingMode.Floor);

        var standard = Assert.Single(summary);
        Assert.Equal(315m, standard.AmountExcludingTax);
        Assert.Equal(31m, standard.TaxAmount);
        Assert.Equal(346m, standard.AmountIncludingTax);
    }

    [Fact]
    public void 標準税率と軽減税率が混在する場合は税率ごとに区分して集計する()
    {
        TaxableLine[] lines =
        [
            new(1_000m, Standard),
            new(2_345m, Reduced),
            new(500m, Standard),
            new(1_111m, Reduced),
        ];

        var summary = TaxCalculator.SummarizeByRate(lines, RoundingMode.Floor);

        Assert.Collection(
            summary,
            s =>
            {
                Assert.Equal(TaxCategory.Standard, s.TaxRate.Category);
                Assert.Equal(1_500m, s.AmountExcludingTax);
                Assert.Equal(150m, s.TaxAmount);
            },
            s =>
            {
                Assert.Equal(TaxCategory.Reduced, s.TaxRate.Category);
                Assert.Equal(3_456m, s.AmountExcludingTax);
                Assert.Equal(276m, s.TaxAmount); // 276.48 → 276
            });
    }

    [Theory]
    [InlineData(RoundingMode.Floor, 276)]
    [InlineData(RoundingMode.HalfUp, 276)]
    [InlineData(RoundingMode.Ceiling, 277)]
    public void 端数処理方法に応じて消費税額が変わる(RoundingMode mode, int expected)
    {
        var summary = TaxCalculator.SummarizeByRate([new TaxableLine(3_456m, Reduced)], mode);

        Assert.Equal(expected, Assert.Single(summary).TaxAmount);
    }

    [Fact]
    public void 赤伝のマイナス金額は絶対値で端数処理して符号を戻す()
    {
        // 黒伝 315円 → 税 31円 なので、取り消す赤伝は -315円 → 税 -31円 にならないと相殺できない。
        var summary = TaxCalculator.SummarizeByRate([new TaxableLine(-315m, Standard)], RoundingMode.Floor);

        Assert.Equal(-31m, Assert.Single(summary).TaxAmount);
    }

    [Fact]
    public void 非課税は消費税ゼロ()
    {
        var exempt = TaxRateTable.Get(TaxCategory.Exempt, Today);

        var summary = TaxCalculator.SummarizeByRate([new TaxableLine(10_000m, exempt)], RoundingMode.Floor);

        Assert.Equal(0m, Assert.Single(summary).TaxAmount);
    }
}
