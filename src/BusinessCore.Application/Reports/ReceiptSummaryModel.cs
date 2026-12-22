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
{
    /// <summary>前年同期と比べるか。</summary>
    public bool Compare => PreviousPeriod is not null;

    /// <summary>
    /// 入金日の開始が2月29日で前年同期と比べるか。このとき前年同期の見出しは前年の2月28日から始まるが、
    /// 1年進めると今の期間の外になるので、前年の2月28日の入金は前年同期に入らない。
    /// </summary>
    public bool PreviousStartsAfterHeading => Compare && From is { Month: 2, Day: 29 };

    /// <summary>合計の増減。</summary>
    public decimal? Difference => SummaryComparison.Difference(Total.Amount, PreviousAmount);

    /// <summary>合計の前年比（1.0 が100%）。</summary>
    public decimal? Ratio => SummaryComparison.Ratio(Total.Amount, PreviousAmount);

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

    /// <summary>集計の見出し（「請求先別」「請求先別・区分別」など）。</summary>
    public string Title => Second is { } second ? $"{AxisName(First)}別・{AxisName(second)}別" : $"{AxisName(First)}別";

    /// <summary>行がないか。</summary>
    public bool IsEmpty => Groups.Count == 0;
}

/// <summary>入金集計の PDF を作る。</summary>
public interface IReceiptSummaryRenderer
{
    /// <summary>入金集計を PDF にする。</summary>
    /// <param name="model">集計の内容。</param>
    /// <returns>PDF のバイト列。</returns>
    byte[] Render(ReceiptSummaryModel model);
}
