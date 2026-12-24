namespace BusinessCore.Domain.Tax;

/// <summary>税計算の対象となる明細（税抜金額と税率）。</summary>
/// <param name="AmountExcludingTax">税抜金額。</param>
/// <param name="TaxRate">適用する税率。</param>
public readonly record struct TaxableLine(decimal AmountExcludingTax, TaxRate TaxRate);

/// <summary>税率ごとの集計結果。適格請求書に記載する「税率ごとに区分した合計額と消費税額」。</summary>
/// <param name="TaxRate">税率。</param>
/// <param name="AmountExcludingTax">税抜金額の合計。</param>
/// <param name="TaxAmount">消費税額。</param>
public sealed record TaxSummary(TaxRate TaxRate, decimal AmountExcludingTax, decimal TaxAmount)
{
    /// <summary>税込金額。</summary>
    public decimal AmountIncludingTax => AmountExcludingTax + TaxAmount;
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
            .Select(g => new TaxSummary(g.Key, g.Sum(p => p.AmountExcludingTax), g.Sum(p => p.TaxAmount)))
            .OrderByDescending(s => s.TaxRate.Rate).ThenBy(s => s.TaxRate.Category)
            .ToList();
    }

    /// <summary>
    /// 税抜経理で、明細を税率ごとに合計してから消費税額を計算する。
    /// インボイス制度では、端数処理は「1つの適格請求書につき、税率ごとに1回」と決まっている。
    /// 明細ごとに端数処理して足し上げる方法は認められない。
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
                var subtotal = g.Sum(l => l.AmountExcludingTax);
                var tax = Rounding.ToYen(subtotal * g.Key.Rate, rounding);
                return new TaxSummary(g.Key, subtotal, tax);
            })
            .OrderByDescending(s => s.TaxRate.Rate).ThenBy(s => s.TaxRate.Category)
            .ToList();
    }
}
