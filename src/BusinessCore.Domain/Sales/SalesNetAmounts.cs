using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Sales;

/// <summary>明細ごとの税抜金額（<c>NetAmount</c>）の決め方。受注と伝票で共通。</summary>
internal static class SalesNetAmounts
{
    /// <summary>
    /// 明細ごとの税抜金額を決める。外税の明細（と税額のない区分の明細）は金額のまま。
    /// 内税の明細は「税込額－税込額×税率÷(1＋税率)（端数処理）」とし、税率ごとの合計が
    /// 税の計算結果の「内税分の税込額－内税分の消費税」に合うように、
    /// 金額の絶対値が最大の明細（同額なら行の順が前の方）で差を調整する。
    /// </summary>
    /// <param name="lines">税計算の対象の明細（受注・伝票の明細の順）。</param>
    /// <param name="taxes">その明細の税率ごとの計算結果。</param>
    /// <param name="rounding">消費税の端数処理方法。</param>
    /// <returns>明細と同じ順の税抜金額。</returns>
    internal static decimal[] Allocate(IReadOnlyList<TaxableLine> lines, IReadOnlyList<SalesTaxLine> taxes, RoundingMode rounding)
    {
        var result = lines.Select(l => l.Amount).ToArray();
        foreach (var tax in taxes)
        {
            var inclusive = Enumerable.Range(0, lines.Count)
                .Where(i => lines[i].IsInclusive && lines[i].TaxRate == tax.TaxRate)
                .ToList();
            if (inclusive.Count == 0)
            {
                continue;
            }

            foreach (var i in inclusive)
            {
                result[i] = lines[i].Amount - Rounding.ToYen(lines[i].Amount * tax.TaxRate.Rate / (1 + tax.TaxRate.Rate), rounding);
            }

            var difference = tax.InclusiveAmount - tax.IncludedTax - inclusive.Sum(i => result[i]);
            if (difference != 0)
            {
                var target = inclusive.OrderByDescending(i => Math.Abs(lines[i].Amount)).ThenBy(i => i).First();
                result[target] += difference;
            }
        }

        return result;
    }
}
