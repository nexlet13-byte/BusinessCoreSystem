using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Sales;

/// <summary>伝票の税率ごとの金額と消費税。</summary>
/// <param name="CalculatedTax">設定どおりに自動計算した消費税。</param>
/// <param name="EnteredTax">手入力した消費税（伝票単位のみ）。</param>
public sealed record SalesTaxLine(
    TaxRate TaxRate, decimal AmountExcludingTax, decimal CalculatedTax, decimal? EnteredTax,
    bool Adjustable, string? Error, string? Warning)
{
    /// <summary>消費税調整の行で加減する額。</summary>
    public decimal AdditionalTax { get; init; }

    /// <summary>採用する消費税。手入力がエラーの場合は自動計算の値。消費税調整の額を加える。</summary>
    public decimal TaxAmount => (Adjustable && Error is null ? EnteredTax ?? CalculatedTax : CalculatedTax) + AdditionalTax;
}

public static class SalesTax
{
    /// <summary>
    /// 1枚の伝票の消費税を計算する。計算単位が「伝票」の場合は、相手の計算に合わせるための手入力を反映できる。
    /// 打ち間違いを防ぐため、自動計算との差は「その税率の明細行数」円まで
    /// （相手が明細ごとに丸めていても、この幅に収まる）。
    /// </summary>
    public static IReadOnlyList<SalesTaxLine> Calculate(
        IEnumerable<TaxableLine> lines, TradeSettings settings, IReadOnlyDictionary<TaxCategory, decimal>? entered = null,
        IReadOnlyDictionary<TaxCategory, decimal>? additional = null)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(settings);

        var slip = lines.ToList();
        var lineCounts = slip.GroupBy(l => l.TaxRate).ToDictionary(g => g.Key, g => g.Count());

        return TaxCalculator.Calculate([slip], settings.TaxUnit, settings.TaxRounding)
            .Select(summary =>
            {
                var adjustable = settings.TaxUnit == TaxCalculationUnit.Slip && summary.TaxRate.Category != TaxCategory.Exempt;
                decimal? value = adjustable && entered is not null && entered.TryGetValue(summary.TaxRate.Category, out var v) ? v : null;
                var (error, warning) = value is { } tax ? Check(summary, tax, lineCounts[summary.TaxRate]) : (null, null);
                return new SalesTaxLine(
                    summary.TaxRate, summary.AmountExcludingTax, summary.TaxAmount, value, adjustable, error, warning)
                {
                    AdditionalTax = additional?.GetValueOrDefault(summary.TaxRate.Category) ?? 0,
                };
            })
            .ToList();
    }

    private static (string? Error, string? Warning) Check(TaxSummary calculated, decimal entered, int lineCount)
    {
        var label = calculated.TaxRate.Label;
        if (entered != decimal.Truncate(entered))
        {
            return ($"{label}の消費税は円単位で入力してください。", null);
        }

        if (Math.Abs(entered - calculated.TaxAmount) > lineCount)
        {
            return ($"{label}の消費税は、自動計算（{calculated.TaxAmount:N0}円）との差を{lineCount}円以内にしてください。", null);
        }

        var exact = calculated.AmountExcludingTax * calculated.TaxRate.Rate;
        var low = Rounding.ToYen(exact, RoundingMode.Floor);
        var high = Rounding.ToYen(exact, RoundingMode.Ceiling);
        var outside = entered < Math.Min(low, high) || entered > Math.Max(low, high);
        return (null, outside ? $"{label}の消費税が、インボイス制度の端数処理（切り捨て〜切り上げ）の範囲を外れています。" : null);
    }
}
