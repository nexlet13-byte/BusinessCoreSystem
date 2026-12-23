namespace BusinessCore.Application.Reports;

/// <summary>
/// 集計（売上集計・入金集計）の共通の内容。条件、行、合計、前年同期との比較と、画面・PDF 向けの表（<see cref="ToTable"/>）を持つ。
/// </summary>
/// <typeparam name="TAxis">軸の列挙型。</typeparam>
/// <typeparam name="TAmounts">金額の型。</typeparam>
/// <param name="From">日付の開始。</param>
/// <param name="To">日付の終了。</param>
/// <param name="Conditions">指定した条件（帳票の見出しに出す）。指定がなければ空。</param>
/// <param name="First">1段目の軸。</param>
/// <param name="Second">2段目の軸。なしは null。</param>
/// <param name="Groups">1段目の軸の値ごとのまとまり。</param>
/// <param name="Total">合計。</param>
/// <param name="PreviousPeriod">比べる前年同期の期間。前年同期と比べないときは null。</param>
/// <param name="PreviousAmount">前年同期の金額の合計。前年同期と比べないときは null。</param>
public abstract record SummaryModel<TAxis, TAmounts>(
    DateOnly From, DateOnly To, string Conditions, TAxis First, TAxis? Second,
    IReadOnlyList<SummaryGroup<TAmounts>> Groups, TAmounts Total, ReportPeriod? PreviousPeriod, decimal? PreviousAmount)
    where TAxis : struct, Enum
    where TAmounts : ISummaryAmounts
{
    /// <summary>前年同期と比べるか。</summary>
    public bool Compare => PreviousPeriod is not null;

    /// <summary>
    /// 日付の開始が2月29日で前年同期と比べるか。このとき前年同期の見出しは前年の2月28日から始まるが、
    /// 1年進めると今の期間の外になるので、前年の2月28日の分は前年同期に入らない。
    /// </summary>
    public bool PreviousStartsAfterHeading => Compare && From is { Month: 2, Day: 29 };

    /// <summary>合計の増減。</summary>
    public decimal? Difference => SummaryComparison.Difference(Total.Amount, PreviousAmount);

    /// <summary>合計の前年比（1.0 が100%）。</summary>
    public decimal? Ratio => SummaryComparison.Ratio(Total.Amount, PreviousAmount);

    /// <summary>集計の見出し（「得意先別」「得意先別・商品別」など）。</summary>
    public string Title => Second is { } second ? $"{AxisLabel(First)}別・{AxisLabel(second)}別" : $"{AxisLabel(First)}別";

    /// <summary>行がないか。</summary>
    public bool IsEmpty => Groups.Count == 0;

    /// <summary>
    /// 集計の種類ごとの違い（名前・金額の列）。列の見出しは前年同期と比べるかで変わるので、フィールドに保存せず、呼ぶたびに作る
    /// （<c>with</c> で作った別のモデルに古い値が残らないようにする）。
    /// </summary>
    private protected abstract SummaryTemplate<TAmounts> Template { get; }

    /// <summary>軸の名前（見出し）。</summary>
    /// <param name="axis">軸。</param>
    /// <returns>表示名。</returns>
    protected abstract string AxisLabel(TAxis axis);

    /// <summary>
    /// 集計を CSV にする。金額の列は画面・PDF と同じ定義（<see cref="Template"/>）から作るので、列を足したときに CSV の入れ忘れが起きない。
    /// </summary>
    /// <returns>CSV の中身。</returns>
    public byte[] ToCsv()
    {
        var columns = Template.Columns;
        return SummaryBuilder.ToCsv(
            AxisLabel(First),
            Second is { } second ? AxisLabel(second) : null,
            [.. columns.Select(c => c.Heading)],
            Compare,
            Groups,
            amounts => [.. columns.Select(c => c.Csv(amounts))]);
    }

    /// <summary>画面と PDF に出す表を作る。</summary>
    /// <returns>表示用に平らにした表。</returns>
    public SummaryTable ToTable()
    {
        var template = Template;
        var hasSecond = Second is not null;

        IReadOnlyList<SummaryCell> Cells(TAmounts amounts, decimal? previous, decimal? difference, decimal? ratio)
        {
            var cells = template.Columns.Select(c => c.Cell(amounts)).ToList();
            if (Compare)
            {
                cells.Add(new SummaryCell($"{previous ?? 0m:N0}"));
                cells.Add(new SummaryCell(SummaryComparison.DifferenceText(difference), RedOnScreen: difference < 0));
                cells.Add(new SummaryCell(SummaryComparison.RatioText(ratio)));
            }

            return cells;
        }

        var rows = new List<SummaryTableRow>();
        foreach (var group in Groups)
        {
            if (!hasSecond)
            {
                rows.Add(new(SummaryRowKind.Body, [group.Label], Cells(group.Amounts, group.PreviousAmount, group.Difference, group.Ratio)));
                continue;
            }

            rows.AddRange(group.Rows.Select(row =>
                new SummaryTableRow(SummaryRowKind.Body, [group.Label, row.Label], Cells(row.Amounts, row.PreviousAmount, row.Difference, row.Ratio))));
            rows.Add(new(SummaryRowKind.Subtotal, [$"{group.Label}　小計"], Cells(group.Amounts, group.PreviousAmount, group.Difference, group.Ratio)));
        }

        var columns = template.Columns.Select(c => new SummaryTableColumn(c.Heading, c.PdfHeading, c.Narrow)).ToList();
        if (Compare)
        {
            columns.Add(new("前年同期", "前年同期", false));
            columns.Add(new("増減", "増減", false));
            columns.Add(new("前年比", "前年比", true));
        }

        return new SummaryTable(
            template.Id, template.ReportName, template.DateName, template.Noun, Title, From, To, Conditions, PreviousPeriod,
            template.ExplainsLeapDay && PreviousStartsAfterHeading
                ? $"{template.DateName}の開始が2月29日のため、前年の2月28日の{template.Noun}は前年同期に含みません。"
                : null,
            hasSecond ? [AxisLabel(First), AxisLabel(Second!.Value)] : [AxisLabel(First)],
            columns,
            rows,
            Cells(Total, PreviousAmount, Difference, Ratio));
    }
}
