using BusinessCore.Application.Common;

namespace BusinessCore.Application.Reports;

/// <summary>入金集計で行にできる軸。</summary>
public enum ReceiptSummaryAxis
{
    /// <summary>入金日（日ごと）。</summary>
    Day = 1,

    /// <summary>入金月（月ごと）。</summary>
    Month = 2,

    /// <summary>請求先。</summary>
    Customer = 3,

    /// <summary>入金の区分（振込・現金・手数料など。区分の扱いごと）。</summary>
    Category = 4,

    /// <summary>銀行口座（口座のない明細は「口座なし」）。</summary>
    BankAccount = 5,

    /// <summary>営業担当者（得意先マスタの今の担当者）。</summary>
    Staff = 6,
}

/// <summary>入金集計の金額。</summary>
/// <param name="Count">入金の枚数（赤伝は引く。取り消された入金の枚数は0になる）。</param>
/// <param name="Amount">入金額（明細の金額の合計。赤伝はマイナス）。</param>
public sealed record ReceiptSummaryAmounts(int Count, decimal Amount) : ISummaryAmounts;

/// <summary>入金集計。</summary>
/// <param name="From">入金日の開始。</param>
/// <param name="To">入金日の終了。</param>
/// <param name="Conditions">指定した条件（帳票の見出しに出す）。指定がなければ空。</param>
/// <param name="First">1段目の軸。</param>
/// <param name="Second">2段目の軸。なしは null。</param>
/// <param name="Groups">1段目の軸の値ごとのまとまり。</param>
/// <param name="Total">合計。</param>
/// <param name="PreviousPeriod">比べる前年同期の期間。前年同期と比べないときは null。</param>
/// <param name="PreviousAmount">前年同期の入金額の合計。前年同期と比べないときは null。</param>
public sealed record ReceiptSummaryModel(
    DateOnly From, DateOnly To, string Conditions, ReceiptSummaryAxis First, ReceiptSummaryAxis? Second,
    IReadOnlyList<SummaryGroup<ReceiptSummaryAmounts>> Groups, ReceiptSummaryAmounts Total,
    ReportPeriod? PreviousPeriod = null, decimal? PreviousAmount = null)
    : SummaryModel<ReceiptSummaryAxis, ReceiptSummaryAmounts>(From, To, Conditions, First, Second, Groups, Total, PreviousPeriod, PreviousAmount)
{
    /// <summary>軸の名前（見出し）。</summary>
    /// <param name="axis">軸。</param>
    /// <returns>表示名。</returns>
    public static string AxisName(ReceiptSummaryAxis axis) => axis switch
    {
        ReceiptSummaryAxis.Day => "入金日",
        ReceiptSummaryAxis.Month => "入金月",
        ReceiptSummaryAxis.Customer => "請求先",
        ReceiptSummaryAxis.Category => "区分",
        ReceiptSummaryAxis.BankAccount => "銀行口座",
        ReceiptSummaryAxis.Staff => "担当者",
        _ => axis.ToString(),
    };

    /// <inheritdoc/>
    protected override string AxisLabel(ReceiptSummaryAxis axis) => AxisName(axis);

    /// <inheritdoc/>
    private protected override SummaryTemplate<ReceiptSummaryAmounts> Template => new(
        "receiptSummary", "入金集計", "入金日", "入金", true,
        [
            new("件数", "件数", true, a => new($"{a.Count:N0}"), a => Csv.Number(a.Count)),
            // マイナスの入金額（赤伝だけの期間など）は赤字にする（入金明細一覧と同じ）。
            new("入金額", "入金額", false, a => new($"{a.Amount:N0}", RedOnScreen: a.Amount < 0, RedInPdf: a.Amount < 0), a => Csv.Number(a.Amount)),
        ]);
}

/// <summary>入金集計の PDF を作る。</summary>
public interface IReceiptSummaryRenderer
{
    /// <summary>入金集計を PDF にする。</summary>
    /// <param name="model">集計の内容。</param>
    /// <returns>PDF のバイト列。</returns>
    byte[] Render(ReceiptSummaryModel model);
}
