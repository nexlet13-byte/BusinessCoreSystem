using System.Globalization;

namespace BusinessCore.Application.Reports;

/// <summary>売上集計で行にできる軸。</summary>
public enum SalesSummaryAxis
{
    /// <summary>売上日（日ごと。日報）。</summary>
    Day = 1,

    /// <summary>売上月（月ごと。月報）。</summary>
    Month = 2,

    /// <summary>得意先。</summary>
    Customer = 3,

    /// <summary>請求先。</summary>
    BillingCustomer = 4,

    /// <summary>営業担当者（売上伝票に付いている担当者）。</summary>
    Staff = 5,

    /// <summary>部署（売上伝票に付いている部署）。</summary>
    Department = 6,

    /// <summary>商品。</summary>
    Product = 7,
}

/// <summary>売上集計の金額。</summary>
/// <param name="Count">伝票数（赤伝は引く。取り消された売上の伝票数は0になる）。</param>
/// <param name="Quantity">数量（基本単位）。複数の商品をまとめた行では、単位が違うので null。</param>
/// <param name="Amount">売上（税抜）。</param>
/// <param name="Tax">消費税。商品の軸を含む集計では、明細ごとの税額が決まらないので 0。</param>
public sealed record SalesSummaryAmounts(int Count, decimal? Quantity, decimal Amount, decimal Tax)
{
    /// <summary>売上（税込）。</summary>
    public decimal AmountWithTax => Amount + Tax;
}

/// <summary>前年同期との比較（増減と前年比）の計算。</summary>
public static class SalesSummaryComparison
{
    /// <summary>増減（今の売上 − 前年同期の売上）。</summary>
    /// <param name="amount">今の売上（税抜）。</param>
    /// <param name="previous">前年同期の売上。比較しないときは null。</param>
    /// <returns>増減。比較しないときは null。</returns>
    public static decimal? Difference(decimal amount, decimal? previous) => previous is { } p ? amount - p : null;

    /// <summary>
    /// 前年比（今の売上 ÷ 前年同期の売上。1.0 が100%）。前年同期が0のときは比べられないので null。
    /// 前年同期がマイナス（返品や赤伝が売上を上回った）のときも、割合の向きが逆になって意味が通らないので null。
    /// </summary>
    /// <param name="amount">今の売上（税抜）。</param>
    /// <param name="previous">前年同期の売上。比較しないときは null。</param>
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

/// <summary>売上集計の1行（軸の値ごと）。</summary>
/// <param name="Label">軸の値の表示（「得意先コード 名称」「2026/12/18」など）。</param>
/// <param name="Amounts">金額。</param>
/// <param name="PreviousAmount">前年同期の売上（税抜）。前年同期と比べないときは null。</param>
public sealed record SalesSummaryRow(string Label, SalesSummaryAmounts Amounts, decimal? PreviousAmount = null)
{
    /// <summary>増減。</summary>
    public decimal? Difference => SalesSummaryComparison.Difference(Amounts.Amount, PreviousAmount);

    /// <summary>前年比（1.0 が100%）。</summary>
    public decimal? Ratio => SalesSummaryComparison.Ratio(Amounts.Amount, PreviousAmount);
}

/// <summary>1段目の軸の値ごとのまとまり。2段目の軸がなければ、行は空で、金額はこのまとまりの1行分。</summary>
/// <param name="Label">1段目の軸の値の表示。</param>
/// <param name="Amounts">小計（2段目がなければ、その行の金額）。</param>
/// <param name="Rows">2段目の軸の行。</param>
/// <param name="PreviousAmount">前年同期の売上（税抜。小計、2段目がなければその行の分）。前年同期と比べないときは null。</param>
public sealed record SalesSummaryGroup(
    string Label, SalesSummaryAmounts Amounts, IReadOnlyList<SalesSummaryRow> Rows, decimal? PreviousAmount = null)
{
    /// <summary>増減。</summary>
    public decimal? Difference => SalesSummaryComparison.Difference(Amounts.Amount, PreviousAmount);

    /// <summary>前年比（1.0 が100%）。</summary>
    public decimal? Ratio => SalesSummaryComparison.Ratio(Amounts.Amount, PreviousAmount);
}

/// <summary>売上集計。</summary>
/// <param name="From">売上日の開始。</param>
/// <param name="To">売上日の終了。</param>
/// <param name="Conditions">指定した条件（帳票の見出しに出す）。指定がなければ空。</param>
/// <param name="First">1段目の軸。</param>
/// <param name="Second">2段目の軸。なしは null。</param>
/// <param name="Groups">1段目の軸の値ごとのまとまり。</param>
/// <param name="Total">合計。</param>
/// <param name="ShowsTax">消費税と税込の列を出すか。商品の軸を含むときは出さない。</param>
/// <param name="ShowsQuantity">数量の列を出すか。商品の軸を含むときだけ出す。</param>
/// <param name="PreviousPeriod">比べる前年同期の期間。前年同期と比べないときは null。</param>
/// <param name="PreviousAmount">前年同期の売上（税抜）の合計。前年同期と比べないときは null。</param>
public sealed record SalesSummaryModel(
    DateOnly From, DateOnly To, string Conditions, SalesSummaryAxis First, SalesSummaryAxis? Second,
    IReadOnlyList<SalesSummaryGroup> Groups, SalesSummaryAmounts Total, bool ShowsTax, bool ShowsQuantity,
    ReportPeriod? PreviousPeriod = null, decimal? PreviousAmount = null)
{
    /// <summary>前年同期と比べるか。</summary>
    public bool Compare => PreviousPeriod is not null;

    /// <summary>合計の増減。</summary>
    public decimal? Difference => SalesSummaryComparison.Difference(Total.Amount, PreviousAmount);

    /// <summary>合計の前年比（1.0 が100%）。</summary>
    public decimal? Ratio => SalesSummaryComparison.Ratio(Total.Amount, PreviousAmount);

    /// <summary>軸の名前（見出し）。</summary>
    /// <param name="axis">軸。</param>
    /// <returns>表示名。</returns>
    public static string AxisName(SalesSummaryAxis axis) => axis switch
    {
        SalesSummaryAxis.Day => "売上日",
        SalesSummaryAxis.Month => "売上月",
        SalesSummaryAxis.Customer => "得意先",
        SalesSummaryAxis.BillingCustomer => "請求先",
        SalesSummaryAxis.Staff => "担当者",
        SalesSummaryAxis.Department => "部署",
        SalesSummaryAxis.Product => "商品",
        _ => axis.ToString(),
    };

    /// <summary>集計の見出し（「得意先別」「得意先別・商品別」など）。</summary>
    public string Title => Second is { } second ? $"{AxisName(First)}別・{AxisName(second)}別" : $"{AxisName(First)}別";

    /// <summary>行がないか。</summary>
    public bool IsEmpty => Groups.Count == 0;
}

/// <summary>売上集計の PDF を作る。</summary>
public interface ISalesSummaryRenderer
{
    /// <summary>売上集計を PDF にする。</summary>
    /// <param name="model">集計の内容。</param>
    /// <returns>PDF のバイト列。</returns>
    byte[] Render(SalesSummaryModel model);
}
