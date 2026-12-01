using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Tests.Tax;

public class TaxCalculationUnitTests
{
    private static readonly TaxRate Standard = TaxRateTable.Get(TaxCategory.Standard, new DateOnly(2027, 1, 1));

    /// <summary>105円の明細が3行ある伝票が2枚。</summary>
    private static readonly IReadOnlyList<IReadOnlyList<TaxableLine>> TwoSlips =
    [
        [new(105m, Standard), new(105m, Standard), new(105m, Standard)],
        [new(105m, Standard), new(105m, Standard), new(105m, Standard)],
    ];

    [Theory]
    [InlineData(TaxCalculationUnit.Invoice, RoundingMode.Floor, 63)]   // 630×10% = 63
    [InlineData(TaxCalculationUnit.Slip, RoundingMode.Floor, 62)]      // 31.5→31 が2枚
    [InlineData(TaxCalculationUnit.Slip, RoundingMode.HalfUp, 64)]     // 31.5→32 が2枚
    [InlineData(TaxCalculationUnit.Line, RoundingMode.Floor, 60)]      // 10.5→10 が6行
    [InlineData(TaxCalculationUnit.Line, RoundingMode.Ceiling, 66)]    // 10.5→11 が6行
    public void 計算単位と丸め方で消費税額が変わる(TaxCalculationUnit unit, RoundingMode rounding, int expected)
    {
        var summary = Assert.Single(TaxCalculator.Calculate(TwoSlips, unit, rounding));

        Assert.Equal(630m, summary.AmountExcludingTax);
        Assert.Equal(expected, summary.TaxAmount);
    }

    [Fact]
    public void 得意先が指定なしの項目は会社の設定を使う()
    {
        var company = new CompanyProfile
        {
            TaxCalculationUnit = TaxCalculationUnit.Slip, TaxRounding = RoundingMode.HalfUp, AmountRounding = RoundingMode.Ceiling,
        };
        var customer = new Customer { TaxRounding = RoundingMode.Floor };

        var settings = TradeSettings.Resolve(company, customer);

        Assert.Equal(new TradeSettings(TaxCalculationUnit.Slip, RoundingMode.Floor, RoundingMode.Ceiling), settings);
    }

    [Fact]
    public void 会社の設定もなければ請求単位の切り捨て()
        => Assert.Equal(TradeSettings.Default, TradeSettings.Resolve(null, null));
}
