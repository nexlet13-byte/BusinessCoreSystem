using BusinessCore.Application.Common;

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
public sealed record SalesSummaryAmounts(int Count, decimal? Quantity, decimal Amount, decimal Tax) : ISummaryAmounts
{
    /// <summary>売上（税込）。</summary>
    public decimal AmountWithTax => Amount + Tax;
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
    IReadOnlyList<SummaryGroup<SalesSummaryAmounts>> Groups, SalesSummaryAmounts Total, bool ShowsTax, bool ShowsQuantity,
    ReportPeriod? PreviousPeriod = null, decimal? PreviousAmount = null)
    : SummaryModel<SalesSummaryAxis, SalesSummaryAmounts>(From, To, Conditions, First, Second, Groups, Total, PreviousPeriod, PreviousAmount)
{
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

    /// <inheritdoc/>
    protected override string AxisLabel(SalesSummaryAxis axis) => AxisName(axis);

    /// <inheritdoc/>
    private protected override SummaryTemplate<SalesSummaryAmounts> Template => new(
        "salesSummary", "売上集計", "売上日", "売上", true,
        [
            new("伝票数", "伝票数", true, a => new($"{a.Count:N0}"), a => Csv.Number(a.Count)),
            .. ShowsQuantity
                ? (SummaryColumn<SalesSummaryAmounts>[])[new("数量（基本単位）", "数量", false, a => new(a.Quantity is { } q ? $"{q:#,##0.########}" : "－"), a => Csv.Number(a.Quantity))]
                : [],
            // 前年同期の列が増えると金額の列が狭くなるので、PDF はそのときだけ短い見出しにする。
            new("売上（税抜）", Compare ? "税抜売上" : "売上（税抜）", false, a => new($"{a.Amount:N0}"), a => Csv.Number(a.Amount)),
            .. ShowsTax
                ? (SummaryColumn<SalesSummaryAmounts>[])
                [
                    new("消費税", "消費税", false, a => new($"{a.Tax:N0}"), a => Csv.Number(a.Tax)),
                    new("売上（税込）", Compare ? "税込売上" : "売上（税込）", false, a => new($"{a.AmountWithTax:N0}"), a => Csv.Number(a.AmountWithTax)),
                ]
                : [],
        ]);
}

/// <summary>売上集計の PDF を作る。</summary>
public interface ISalesSummaryRenderer
{
    /// <summary>売上集計を PDF にする。</summary>
    /// <param name="model">集計の内容。</param>
    /// <returns>PDF のバイト列。</returns>
    byte[] Render(SalesSummaryModel model);
}
