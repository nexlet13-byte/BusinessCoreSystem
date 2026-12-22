using System.Globalization;

namespace BusinessCore.Application.Reports;

/// <summary>集計（売上集計・入金集計）の、前年同期との比較（増減と前年比）の計算。</summary>
public static class SummaryComparison
{
    /// <summary>増減（今の金額 − 前年同期の金額）。</summary>
    /// <param name="amount">今の金額。</param>
    /// <param name="previous">前年同期の金額。比較しないときは null。</param>
    /// <returns>増減。比較しないときは null。</returns>
    public static decimal? Difference(decimal amount, decimal? previous) => previous is { } p ? amount - p : null;

    /// <summary>
    /// 前年比（今の金額 ÷ 前年同期の金額。1.0 が100%）。前年同期が0のときは比べられないので null。
    /// 前年同期がマイナス（返品や赤伝が売上を上回った）のときも、割合の向きが逆になって意味が通らないので null。
    /// </summary>
    /// <param name="amount">今の金額。</param>
    /// <param name="previous">前年同期の金額。比較しないときは null。</param>
    /// <returns>前年比。比べられないときは null。</returns>
    public static decimal? Ratio(decimal amount, decimal? previous) => previous is { } p && p > 0 ? amount / p : null;

    /// <summary>前年比を、小数1桁のパーセントにする（1.234 → 123.4）。画面・PDF・CSV で同じ値にそろえる。</summary>
    /// <param name="ratio">前年比（1.0 が100%）。</param>
    /// <returns>パーセント。比べられないときは null。</returns>
    public static decimal? Percent(decimal? ratio) => ratio is { } r ? Math.Round(r * 100, 1, MidpointRounding.AwayFromZero) : null;

    /// <summary>画面・PDF に出す前年比の文字列（小数1桁のパーセント。比べられないときは「－」）。</summary>
    /// <param name="ratio">前年比（1.0 が100%）。</param>
    /// <returns>表示する文字列。</returns>
    public static string RatioText(decimal? ratio)
        => Percent(ratio) is { } percent ? percent.ToString("N1", CultureInfo.InvariantCulture) + "%" : "－";

    /// <summary>画面・PDF に出す増減の文字列（符号付き。比較しないときは空）。</summary>
    /// <param name="difference">増減。</param>
    /// <returns>表示する文字列。</returns>
    public static string DifferenceText(decimal? difference)
        => difference is { } d ? d.ToString("+#,##0;-#,##0;0", CultureInfo.InvariantCulture) : string.Empty;
}

/// <summary>集計の1行（軸の値ごと）。</summary>
/// <typeparam name="TAmounts">金額の型（売上集計は <see cref="SalesSummaryAmounts"/>、入金集計は <see cref="ReceiptSummaryAmounts"/>）。</typeparam>
/// <param name="Label">軸の値の表示（「得意先コード 名称」「2026/12/18」など）。</param>
/// <param name="Amounts">金額。</param>
/// <param name="Amount">金額の主な値（増減・前年比の元。売上は税抜、入金は入金額）。</param>
/// <param name="PreviousAmount">前年同期の金額。前年同期と比べないときは null。</param>
public sealed record SummaryRow<TAmounts>(string Label, TAmounts Amounts, decimal Amount, decimal? PreviousAmount = null)
{
    /// <summary>増減。</summary>
    public decimal? Difference => SummaryComparison.Difference(Amount, PreviousAmount);

    /// <summary>前年比（1.0 が100%）。</summary>
    public decimal? Ratio => SummaryComparison.Ratio(Amount, PreviousAmount);
}

/// <summary>1段目の軸の値ごとのまとまり。2段目の軸がなければ、行は空で、金額はこのまとまりの1行分。</summary>
/// <typeparam name="TAmounts">金額の型。</typeparam>
/// <param name="Label">1段目の軸の値の表示。</param>
/// <param name="Amounts">小計（2段目がなければ、その行の金額）。</param>
/// <param name="Amount">小計の主な値（増減・前年比の元）。</param>
/// <param name="Rows">2段目の軸の行。</param>
/// <param name="PreviousAmount">前年同期の金額（小計、2段目がなければその行の分）。前年同期と比べないときは null。</param>
public sealed record SummaryGroup<TAmounts>(
    string Label, TAmounts Amounts, decimal Amount, IReadOnlyList<SummaryRow<TAmounts>> Rows, decimal? PreviousAmount = null)
{
    /// <summary>増減。</summary>
    public decimal? Difference => SummaryComparison.Difference(Amount, PreviousAmount);

    /// <summary>前年比（1.0 が100%）。</summary>
    public decimal? Ratio => SummaryComparison.Ratio(Amount, PreviousAmount);
}
