using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Tests.Tax;

/// <summary>税区分（標準・軽減・輸出免税・不課税・非課税）の扱い。</summary>
public class TaxCategoryTests
{
    private static readonly DateOnly Today = new(2026, 11, 29);

    [Theory]
    [InlineData(TaxCategory.Standard, true)]
    [InlineData(TaxCategory.Reduced, true)]
    [InlineData(TaxCategory.ExportExempt, false)]
    [InlineData(TaxCategory.OutOfScope, false)]
    [InlineData(TaxCategory.Exempt, false)]
    public void 消費税額を計算する区分は標準と軽減だけ(TaxCategory category, bool taxable)
        => Assert.Equal(taxable, category.IsTaxable());

    [Fact]
    public void 区分の値は既存の値を変えず新しい区分を足す()
    {
        Assert.Equal(1, (int)TaxCategory.Standard);
        Assert.Equal(2, (int)TaxCategory.Reduced);
        Assert.Equal(3, (int)TaxCategory.ExportExempt);
        Assert.Equal(4, (int)TaxCategory.OutOfScope);
        Assert.Equal(9, (int)TaxCategory.Exempt);
        Assert.True(Enum.IsDefined(TaxCategory.OutOfScope));
        Assert.False(Enum.IsDefined((TaxCategory)5));
        Assert.False(Enum.IsDefined((TaxCategory)0));
    }

    [Fact]
    public void 場面ごとに選べる区分()
    {
        Assert.Equal(
            [TaxCategory.Standard, TaxCategory.Reduced, TaxCategory.OutOfScope, TaxCategory.Exempt], TaxCategoryRules.ForProduct);
        Assert.DoesNotContain(TaxCategory.ExportExempt, TaxCategoryRules.ForProduct);
        Assert.Equal(5, TaxCategoryRules.ForSales.Count);
        Assert.Contains(TaxCategory.ExportExempt, TaxCategoryRules.ForSales);
    }

    [Theory]
    [InlineData(TaxCategory.ExportExempt)]
    [InlineData(TaxCategory.OutOfScope)]
    [InlineData(TaxCategory.Exempt)]
    public void 課税でない区分は日付に関係なく税率0(TaxCategory category)
    {
        // 税率表の範囲外の古い日付でも、エラーにならない。
        foreach (var date in new[] { new DateOnly(1990, 1, 1), new DateOnly(2019, 9, 30), Today })
        {
            var rate = TaxRateTable.Get(category, date);
            Assert.Equal(category, rate.Category);
            Assert.Equal(0m, rate.Rate);
        }
    }

    [Fact]
    public void 帳票の表示とラベル()
    {
        Assert.Equal("免税", TaxRateTable.Get(TaxCategory.ExportExempt, Today).Label);
        Assert.Equal("対象外", TaxRateTable.Get(TaxCategory.OutOfScope, Today).Label);
        Assert.Equal("非課税", TaxRateTable.Get(TaxCategory.Exempt, Today).Label);

        // 内訳の見出し：課税の区分は「対象」、消費税額を計算しない区分は「金額」。
        Assert.Equal("10% 対象", TaxRateTable.Get(TaxCategory.Standard, Today).AmountLabel);
        Assert.Equal("8%（軽減） 対象", TaxRateTable.Get(TaxCategory.Reduced, Today).AmountLabel);
        Assert.Equal("免税 金額", TaxRateTable.Get(TaxCategory.ExportExempt, Today).AmountLabel);
        Assert.Equal("対象外 金額", TaxRateTable.Get(TaxCategory.OutOfScope, Today).AmountLabel);
        Assert.Equal("非課税 金額", TaxRateTable.Get(TaxCategory.Exempt, Today).AmountLabel);
    }

    [Fact]
    public void 未定義の区分は税率を返さない()
        => Assert.Throws<ArgumentOutOfRangeException>(() => TaxRateTable.Get((TaxCategory)5, Today));

    [Fact]
    public void 税額0の区分は混ざっても税額0で区分ごとに集計し税率の高い順のあと区分の値の順に並ぶ()
    {
        var lines = new[]
        {
            new TaxableLine(1_000m, TaxRateTable.Get(TaxCategory.Exempt, Today)),
            new TaxableLine(2_000m, TaxRateTable.Get(TaxCategory.OutOfScope, Today)),
            new TaxableLine(3_000m, TaxRateTable.Get(TaxCategory.ExportExempt, Today)),
            new TaxableLine(4_000m, TaxRateTable.Get(TaxCategory.Reduced, Today)),
            new TaxableLine(5_000m, TaxRateTable.Get(TaxCategory.Standard, Today)),
            new TaxableLine(500m, TaxRateTable.Get(TaxCategory.ExportExempt, Today)),
        };

        foreach (var summary in new[]
        {
            TaxCalculator.SummarizeByRate(lines, RoundingMode.Floor),
            TaxCalculator.Calculate([lines], TaxCalculationUnit.Invoice, RoundingMode.Floor),
            TaxCalculator.Calculate([lines], TaxCalculationUnit.Slip, RoundingMode.Floor),
            TaxCalculator.Calculate([lines], TaxCalculationUnit.Line, RoundingMode.Floor),
        })
        {
            Assert.Equal(
                [TaxCategory.Standard, TaxCategory.Reduced, TaxCategory.ExportExempt, TaxCategory.OutOfScope, TaxCategory.Exempt],
                summary.Select(s => s.TaxRate.Category));
            Assert.Equal([500m, 320m, 0m, 0m, 0m], summary.Select(s => s.TaxAmount));
            Assert.Equal(3_500m, summary.Single(s => s.TaxRate.Category == TaxCategory.ExportExempt).AmountExcludingTax);
        }
    }

    [Theory]
    [InlineData(TaxCategory.ExportExempt)]
    [InlineData(TaxCategory.OutOfScope)]
    [InlineData(TaxCategory.Exempt)]
    public void 課税でない区分は消費税の手入力ができない(TaxCategory category)
    {
        var lines = new[] { new TaxableLine(10_000m, TaxRateTable.Get(category, Today)) };
        var settings = new TradeSettings(TaxCalculationUnit.Slip, RoundingMode.Floor, RoundingMode.Floor);

        var result = Assert.Single(SalesTax.Calculate(lines, settings, new Dictionary<TaxCategory, decimal> { [category] = 5m }));

        Assert.False(result.Adjustable);
        Assert.Null(result.EnteredTax);
        Assert.Equal(0m, result.TaxAmount);
    }

    [Theory]
    [InlineData(TaxCategory.ExportExempt)]
    [InlineData(TaxCategory.OutOfScope)]
    [InlineData(TaxCategory.Exempt)]
    public void 消費税調整は課税の区分だけ(TaxCategory category)
    {
        var settings = new TradeSettings(TaxCalculationUnit.Invoice, RoundingMode.Floor, RoundingMode.Floor);
        var spec = new SalesOrderLineSpec(null, "調整", "式", 1, 0, category, LineBehavior.TaxAdjust, "消費税調整", 10);

        var error = Assert.Throws<DomainException>(
            () => SalesSlip.Direct("D", 1, 1, new DateOnly(2027, 1, 10), settings, [spec]));
        Assert.Contains("課税の税区分", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(TaxCategory.ExportExempt)]
    [InlineData(TaxCategory.OutOfScope)]
    [InlineData(TaxCategory.Exempt)]
    public void 入金の値引きで課税でない区分を選ぶと消費税は0円(TaxCategory category)
    {
        var line = Assert.Single(Register(5_500, category).Lines);

        Assert.Equal(category, line.TaxCategory);
        Assert.Equal(0m, line.TaxAmount);
    }

    [Fact]
    public void 入金の税区分が未定義の値なら断る()
    {
        var error = Assert.Throws<DomainException>(() => Register(5_500, (TaxCategory)7));
        Assert.Contains("1行目：税区分が正しくありません", error.Message, StringComparison.Ordinal);
    }

    private static Receipt Register(decimal amount, TaxCategory category)
        => Receipt.Register(
            "RC", 1, new DateOnly(2027, 1, 10), [new ReceiptLineSpec(LineBehavior.ReceiptDiscount, "値引き", amount, category)], null,
            r => JournalEntry.Create(
                JournalSourceType.Receipt, "JE", new DateOnly(2027, 1, 10), "テスト",
                [JournalLine.OfDebit(1, r.Total), JournalLine.OfCredit(2, r.Total)]));
}
