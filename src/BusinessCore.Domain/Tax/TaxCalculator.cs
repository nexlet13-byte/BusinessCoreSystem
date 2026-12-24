namespace BusinessCore.Domain.Tax;

/// <summary>税計算の対象となる明細（金額と税率）。</summary>
/// <param name="Amount">金額（数量×単価）。外税の明細では税抜金額、内税の明細では税込金額。</param>
/// <param name="TaxRate">適用する税率。</param>
/// <param name="IsInclusive">単価が税込（内税）か。</param>
public readonly record struct TaxableLine(decimal Amount, TaxRate TaxRate, bool IsInclusive = false);

/// <summary>税率ごとの集計結果。適格請求書に記載する「税率ごとに区分した合計額と消費税額」。</summary>
/// <param name="TaxRate">税率。</param>
/// <param name="ExclusiveAmount">外税（税抜単価）の明細の金額の合計（S）。</param>
/// <param name="InclusiveAmount">内税（税込単価）の明細の金額の合計（G。税込）。</param>
/// <param name="TaxAmount">消費税額の合計（T。外税分と内税分を合わせて1回だけ端数処理した額）。</param>
/// <param name="IncludedTax">そのうち、内税の明細に含まれる消費税額（Ti）。</param>
public sealed record TaxSummary(
    TaxRate TaxRate, decimal ExclusiveAmount, decimal InclusiveAmount, decimal TaxAmount, decimal IncludedTax)
{
    /// <summary>外税の明細だけの集計（内税なし）として作る。</summary>
    /// <param name="taxRate">税率。</param>
    /// <param name="amountExcludingTax">税抜金額の合計。</param>
    /// <param name="taxAmount">消費税額。</param>
    public TaxSummary(TaxRate taxRate, decimal amountExcludingTax, decimal taxAmount)
        : this(taxRate, amountExcludingTax, 0m, taxAmount, 0m)
    {
    }

    /// <summary>税抜金額の合計（N＝S＋G－Ti）。</summary>
    public decimal AmountExcludingTax => ExclusiveAmount + InclusiveAmount - IncludedTax;

    /// <summary>税込金額（N＋T）。</summary>
    public decimal AmountIncludingTax => AmountExcludingTax + TaxAmount;

    /// <summary>端数処理をする前の消費税額（S×税率＋G×税率÷(1＋税率)）。</summary>
    public decimal ExactTax => ExclusiveAmount * TaxRate.Rate + InclusiveAmount * TaxRate.Rate / (1 + TaxRate.Rate);
}

/// <summary>消費税の計算。</summary>
public static class TaxCalculator
{
    /// <summary>
    /// 計算単位に応じて、税率ごとの消費税額を計算する。
    /// 請求単位は全伝票を合計して1回、伝票単位は伝票ごとに1回、明細単位は明細ごとに端数処理する。
    /// </summary>
    /// <param name="slips">伝票ごとの明細の一覧。</param>
    /// <param name="unit">端数処理をする単位。</param>
    /// <param name="rounding">端数処理方法。</param>
    /// <returns>税率の高い順の、税率ごとの集計。</returns>
    public static IReadOnlyList<TaxSummary> Calculate(
        IReadOnlyList<IReadOnlyList<TaxableLine>> slips, TaxCalculationUnit unit, RoundingMode rounding)
    {
        ArgumentNullException.ThrowIfNull(slips);

        var parts = unit switch
        {
            TaxCalculationUnit.Invoice => SummarizeByRate(slips.SelectMany(s => s), rounding),
            TaxCalculationUnit.Slip => slips.SelectMany(s => SummarizeByRate(s, rounding)),
            TaxCalculationUnit.Line => slips.SelectMany(s => s).SelectMany(l => SummarizeByRate([l], rounding)),
            _ => throw new ArgumentOutOfRangeException(nameof(unit), unit, null),
        };

        return parts
            .GroupBy(p => p.TaxRate)
            .Select(g => new TaxSummary(
                g.Key, g.Sum(p => p.ExclusiveAmount), g.Sum(p => p.InclusiveAmount), g.Sum(p => p.TaxAmount), g.Sum(p => p.IncludedTax)))
            .OrderByDescending(s => s.TaxRate.Rate).ThenBy(s => s.TaxRate.Category)
            .ToList();
    }

    /// <summary>
    /// 税抜経理で、明細を税率ごとに合計してから消費税額を計算する。
    /// インボイス制度では、端数処理は「1つの適格請求書につき、税率ごとに1回」と決まっている。
    /// 明細ごとに端数処理して足し上げる方法は認められない。
    /// 外税の明細（S）と内税の明細（G）が混ざる場合も、消費税額は S×税率＋G×税率÷(1＋税率) を税率ごとに1回だけ端数処理する。
    /// 内税の明細に含まれる消費税額（Ti）は G×税率÷(1＋税率) を端数処理した額。
    /// </summary>
    /// <param name="lines">税計算の対象の明細。</param>
    /// <param name="rounding">端数処理方法。</param>
    /// <returns>税率の高い順の、税率ごとの集計。</returns>
    public static IReadOnlyList<TaxSummary> SummarizeByRate(IEnumerable<TaxableLine> lines, RoundingMode rounding)
    {
        ArgumentNullException.ThrowIfNull(lines);

        return lines
            .GroupBy(l => l.TaxRate)
            .Select(g =>
            {
                var exclusive = g.Where(l => !l.IsInclusive).Sum(l => l.Amount);
                var inclusive = g.Where(l => l.IsInclusive).Sum(l => l.Amount);
                var summary = new TaxSummary(g.Key, exclusive, inclusive, 0m, 0m);
                var tax = Rounding.ToYen(summary.ExactTax, rounding);
                var included = Rounding.ToYen(inclusive * g.Key.Rate / (1 + g.Key.Rate), rounding);
                return summary with { TaxAmount = tax, IncludedTax = included };
            })
            .OrderByDescending(s => s.TaxRate.Rate).ThenBy(s => s.TaxRate.Category)
            .ToList();
    }
}
