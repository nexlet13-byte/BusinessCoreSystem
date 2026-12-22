namespace BusinessCore.Application.Reports;

/// <summary>集計の金額。増減・前年比の元になる主な金額を持つ。</summary>
public interface ISummaryAmounts
{
    /// <summary>増減・前年比の元になる金額（売上集計は売上の税抜、入金集計は入金額）。</summary>
    decimal Amount { get; }
}

/// <summary>集計の1行（軸の値ごと）。</summary>
/// <typeparam name="TAmounts">金額の型（売上集計は <see cref="SalesSummaryAmounts"/>、入金集計は <see cref="ReceiptSummaryAmounts"/>）。</typeparam>
/// <param name="Label">軸の値の表示（「得意先コード 名称」「2026/12/18」など）。</param>
/// <param name="Amounts">金額。</param>
/// <param name="PreviousAmount">前年同期の金額。前年同期と比べないときは null。</param>
public sealed record SummaryRow<TAmounts>(string Label, TAmounts Amounts, decimal? PreviousAmount = null)
    where TAmounts : ISummaryAmounts
{
    /// <summary>増減。</summary>
    public decimal? Difference => SummaryComparison.Difference(Amounts.Amount, PreviousAmount);

    /// <summary>前年比（1.0 が100%）。</summary>
    public decimal? Ratio => SummaryComparison.Ratio(Amounts.Amount, PreviousAmount);
}

/// <summary>1段目の軸の値ごとのまとまり。2段目の軸がなければ、行は空で、金額はこのまとまりの1行分。</summary>
/// <typeparam name="TAmounts">金額の型。</typeparam>
/// <param name="Label">1段目の軸の値の表示。</param>
/// <param name="Amounts">小計（2段目がなければ、その行の金額）。</param>
/// <param name="Rows">2段目の軸の行。</param>
/// <param name="PreviousAmount">前年同期の金額（小計、2段目がなければその行の分）。前年同期と比べないときは null。</param>
public sealed record SummaryGroup<TAmounts>(
    string Label, TAmounts Amounts, IReadOnlyList<SummaryRow<TAmounts>> Rows, decimal? PreviousAmount = null)
    where TAmounts : ISummaryAmounts
{
    /// <summary>増減。</summary>
    public decimal? Difference => SummaryComparison.Difference(Amounts.Amount, PreviousAmount);

    /// <summary>前年比（1.0 が100%）。</summary>
    public decimal? Ratio => SummaryComparison.Ratio(Amounts.Amount, PreviousAmount);
}
