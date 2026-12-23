namespace BusinessCore.Application.Reports;

/// <summary>集計の表のマス1つ。</summary>
/// <param name="Text">表示する文字列。</param>
/// <param name="RedOnScreen">画面で赤字にするか。</param>
/// <param name="RedInPdf">PDF で赤字にするか。</param>
public sealed record SummaryCell(string Text, bool RedOnScreen = false, bool RedInPdf = false);

/// <summary>集計の表の、金額の列1つ（見出しと、金額からマスを作る処理）。</summary>
/// <typeparam name="TAmounts">金額の型。</typeparam>
/// <param name="Heading">画面の見出し。</param>
/// <param name="PdfHeading">PDF の見出し（前年同期の列が増えて幅が狭いときだけ短くする見出しがあるため、画面と別にできる）。</param>
/// <param name="Narrow">桁数が少ないので、前年同期の列があるとき PDF で幅を狭くする列か。</param>
/// <param name="Cell">金額から、この列のマスを作る処理。</param>
/// <param name="Csv">金額から、この列の CSV の値を作る処理（画面の書式ではなく、表計算ソフトで加工できる数値。見出しは <paramref name="Heading"/> と同じ）。</param>
internal sealed record SummaryColumn<TAmounts>(string Heading, string PdfHeading, bool Narrow, Func<TAmounts, SummaryCell> Cell, Func<TAmounts, string> Csv);

/// <summary>集計の種類ごとの違い（名前・金額の列・注記の有無。画面・PDF・CSV の列は、ここで一本にしている）。</summary>
/// <typeparam name="TAmounts">金額の型。</typeparam>
/// <param name="Id">画面の表の id。</param>
/// <param name="ReportName">帳票名（「入金集計」）。</param>
/// <param name="DateName">日付の呼び名（「入金日」）。</param>
/// <param name="Noun">集計するものの呼び名（「入金」）。</param>
/// <param name="ExplainsLeapDay">開始日が2月29日の前年同期の注記を出すか。</param>
/// <param name="Columns">金額の列（前年同期・増減・前年比の列は含まない）。</param>
internal sealed record SummaryTemplate<TAmounts>(
    string Id, string ReportName, string DateName, string Noun, bool ExplainsLeapDay, IReadOnlyList<SummaryColumn<TAmounts>> Columns);

/// <summary>集計の表の行の種類。</summary>
public enum SummaryRowKind
{
    /// <summary>明細の行（1段目、または1段目と2段目の値）。</summary>
    Body = 1,

    /// <summary>1段目ごとの小計の行（2段のときだけ）。</summary>
    Subtotal = 2,
}

/// <summary>集計の表の1行。</summary>
/// <param name="Kind">行の種類。</param>
/// <param name="Labels">軸の値の列（明細は1段目の数だけ、小計は1つで軸の列をまたぐ）。</param>
/// <param name="Cells">金額の列のマス（前年同期・増減・前年比を含む）。</param>
public sealed record SummaryTableRow(SummaryRowKind Kind, IReadOnlyList<string> Labels, IReadOnlyList<SummaryCell> Cells);

/// <summary>集計の表（画面と PDF が同じ内容を出すための、表示用に平らにしたもの）。</summary>
/// <param name="Id">画面の表の id。</param>
/// <param name="ReportName">帳票名。</param>
/// <param name="DateName">日付の呼び名。</param>
/// <param name="Noun">集計するものの呼び名。</param>
/// <param name="Title">集計の見出し（「請求先別」など）。</param>
/// <param name="From">日付の開始。</param>
/// <param name="To">日付の終了。</param>
/// <param name="Conditions">指定した条件（帳票の見出しに出す）。</param>
/// <param name="PreviousPeriod">比べる前年同期の期間。比べないときは null。</param>
/// <param name="LeapNote">開始日が2月29日のときの前年同期の注記。ないときは null。</param>
/// <param name="LabelHeadings">軸の列の見出し。</param>
/// <param name="Columns">金額の列（前年同期・増減・前年比を含む）。</param>
/// <param name="Rows">明細と小計の行。</param>
/// <param name="TotalCells">合計の行のマス。</param>
public sealed record SummaryTable(
    string Id, string ReportName, string DateName, string Noun, string Title, DateOnly From, DateOnly To, string Conditions,
    ReportPeriod? PreviousPeriod, string? LeapNote, IReadOnlyList<string> LabelHeadings, IReadOnlyList<SummaryTableColumn> Columns,
    IReadOnlyList<SummaryTableRow> Rows, IReadOnlyList<SummaryCell> TotalCells)
{
    /// <summary>前年同期と比べるか。</summary>
    public bool Compare => PreviousPeriod is not null;

    /// <summary>行がないか。</summary>
    public bool IsEmpty => Rows.Count == 0;

    /// <summary>表全体の列の数（軸の列と金額の列）。</summary>
    public int ColumnCount => LabelHeadings.Count + Columns.Count;

    /// <summary>行がないときの案内。</summary>
    public string EmptyMessage => $"この条件の{Noun}はありません。";
}

/// <summary>集計の表の、金額の列の見出し。</summary>
/// <param name="Heading">画面の見出し。</param>
/// <param name="PdfHeading">PDF の見出し。</param>
/// <param name="Narrow">前年同期の列があるとき PDF で幅を狭くするか。</param>
public sealed record SummaryTableColumn(string Heading, string PdfHeading, bool Narrow);
