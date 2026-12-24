using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Sales;

/// <summary>伝票の税率ごとの金額と消費税。</summary>
/// <param name="CalculatedTax">設定どおりに自動計算した消費税。</param>
/// <param name="EnteredTax">手入力した消費税（伝票単位のみ）。</param>
/// <param name="TaxRate">税率。</param>
/// <param name="ExclusiveAmount">外税（税抜単価）の明細の金額の合計（S）。</param>
/// <param name="InclusiveAmount">内税（税込単価）の明細の金額の合計（G。税込）。</param>
/// <param name="CalculatedIncludedTax">自動計算した、内税の明細に含まれる消費税（Ti）。</param>
/// <param name="Adjustable">消費税を手入力できるか（計算単位が伝票で、課税の税率）。</param>
/// <param name="Error">手入力した消費税が受け付けられない理由（問題がなければ null）。</param>
/// <param name="Warning">受け付けるが確認してほしい内容（なければ null）。</param>
public sealed record SalesTaxLine(
    TaxRate TaxRate, decimal ExclusiveAmount, decimal InclusiveAmount, decimal CalculatedIncludedTax, decimal CalculatedTax,
    decimal? EnteredTax, bool Adjustable, string? Error, string? Warning)
{
    /// <summary>消費税調整の行で加減する額。</summary>
    public decimal AdditionalTax { get; init; }

    /// <summary>手入力した消費税を採用するか（手入力できて、エラーがなく、入力があるとき）。</summary>
    private bool UsesEntered => Adjustable && Error is null && EnteredTax is not null;

    /// <summary>採用する消費税。手入力がエラーの場合は自動計算の値。消費税調整の額を加える。</summary>
    public decimal TaxAmount => (UsesEntered ? EnteredTax!.Value : CalculatedTax) + AdditionalTax;

    /// <summary>
    /// 採用する、内税の明細に含まれる消費税（Ti）。
    /// 内税の明細だけの税率に手入力した場合は、その額を採用する（外税の明細がなければ、手入力の税額がそのまま内税の消費税になる）。
    /// 外税と内税が混ざる税率では、手入力は全体の消費税で、Ti は自動計算のまま。
    /// </summary>
    public decimal IncludedTax => UsesEntered && ExclusiveAmount == 0 && InclusiveAmount != 0
        ? EnteredTax!.Value : CalculatedIncludedTax;

    /// <summary>税抜金額（N＝S＋G－Ti）。</summary>
    public decimal AmountExcludingTax => ExclusiveAmount + InclusiveAmount - IncludedTax;
}

/// <summary>伝票の消費税の計算。</summary>
public static class SalesTax
{
    /// <summary>
    /// 1枚の伝票の消費税を計算する。計算単位が「伝票」の場合は、相手の計算に合わせるための手入力を反映できる。
    /// 打ち間違いを防ぐため、自動計算との差は「その税率の明細行数」円まで
    /// （相手が明細ごとに丸めていても、この幅に収まる）。
    /// </summary>
    /// <param name="lines">伝票の明細。</param>
    /// <param name="settings">取引条件（計算単位と端数処理）。</param>
    /// <param name="entered">税区分ごとの手入力した消費税額。</param>
    /// <param name="additional">消費税調整の行で加減する、税区分ごとの額。</param>
    /// <returns>税率ごとの金額と消費税。</returns>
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
                var adjustable = settings.TaxUnit == TaxCalculationUnit.Slip && summary.TaxRate.Category.IsTaxable();
                decimal? value = adjustable && entered is not null && entered.TryGetValue(summary.TaxRate.Category, out var v) ? v : null;
                var (error, warning) = value is { } tax ? Check(summary, tax, lineCounts[summary.TaxRate]) : (null, null);
                return new SalesTaxLine(
                    summary.TaxRate, summary.ExclusiveAmount, summary.InclusiveAmount, summary.IncludedTax, summary.TaxAmount,
                    value, adjustable, error, warning)
                {
                    AdditionalTax = additional?.GetValueOrDefault(summary.TaxRate.Category) ?? 0,
                };
            })
            .ToList();
    }

    /// <summary>手入力した消費税額を確かめる。</summary>
    /// <param name="calculated">自動計算の結果。</param>
    /// <param name="entered">手入力した消費税額。</param>
    /// <param name="lineCount">その税率の明細の行数。</param>
    /// <returns>受け付けられない場合のエラーと、確認してほしい場合の警告（どちらも、なければ null）。</returns>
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

        var exact = calculated.ExactTax;
        var low = Rounding.ToYen(exact, RoundingMode.Floor);
        var high = Rounding.ToYen(exact, RoundingMode.Ceiling);
        var outside = entered < Math.Min(low, high) || entered > Math.Max(low, high);
        return (null, outside ? $"{label}の消費税が、インボイス制度の端数処理（切り捨て〜切り上げ）の範囲を外れています。" : null);
    }
}
