using System.Globalization;
using BusinessCore.Application.Common;
using BusinessCore.Domain.Common;

namespace BusinessCore.Application.Reports;

/// <summary>集計の元になる1件（売上集計の伝票・明細、入金集計の入金明細）に共通する値。</summary>
internal interface ISummaryFact
{
    /// <summary>日付（前年同期のデータは、今の期間に重ねるために1年進めてある）。</summary>
    DateOnly Date { get; }
}

/// <summary>売上集計と入金集計に共通する、条件の確認・前年同期の重ね合わせ・軸での分け方・CSV の組み立て。</summary>
internal static class SummaryBuilder
{
    /// <summary>軸の値がない行（担当者なし、部署なし、口座なしなど）の並び順で最後にする文字。</summary>
    public const string LastKey = "\uFFFF";

    /// <summary>前年同期は、何年前の期間か。</summary>
    private const int PreviousYears = 1;

    /// <summary>集計の条件が正しいか確かめる。</summary>
    /// <typeparam name="TAxis">軸の列挙型。</typeparam>
    /// <param name="dateName">日付の呼び名（「売上日」「入金日」。メッセージに使う）。</param>
    /// <param name="from">日付の開始。</param>
    /// <param name="to">日付の終了。</param>
    /// <param name="first">1段目の軸。</param>
    /// <param name="second">2段目の軸。なしは null。</param>
    /// <param name="compare">前年同期と比べるか。</param>
    /// <exception cref="DomainException">条件が正しくないとき。</exception>
    public static void Validate<TAxis>(string dateName, DateOnly from, DateOnly to, TAxis first, TAxis? second, bool compare)
        where TAxis : struct, Enum
    {
        if (from > to)
        {
            throw new DomainException($"{dateName}の開始は、終了以前の日付にしてください。");
        }

        if (!Enum.IsDefined(first) || (second is { } defined && !Enum.IsDefined(defined)))
        {
            throw new DomainException("軸の指定が正しくありません。");
        }

        if (second is { } other && EqualityComparer<TAxis>.Default.Equals(other, first))
        {
            throw new DomainException("1段目と2段目には、別の軸を選んでください。");
        }

        if (compare && from.Year <= PreviousYears)
        {
            throw new DomainException($"前年同期と比べられる{dateName}の範囲を指定してください。");
        }
    }

    /// <summary>前年同期の期間（今の期間を1年前にずらしたもの）。</summary>
    /// <param name="period">今の期間。</param>
    /// <returns>前年同期の期間。</returns>
    public static ReportPeriod PreviousPeriod(ReportPeriod period) => period.YearsEarlier(PreviousYears);

    /// <summary>
    /// 前年同期の元データを読み、日付を1年進めて今の期間に重ねる。
    /// こうすると、日・月の軸も、文字列で突き合わせずに今までの軸の関数でそのまま同じ行になる。
    /// </summary>
    /// <typeparam name="TFact">元データの型。</typeparam>
    /// <param name="period">今の期間。前年同期の期間は、ここから求める（<see cref="PreviousPeriod"/>）。</param>
    /// <param name="load">期間を渡して元データを読む処理。</param>
    /// <param name="withDate">元データの日付を、進めた日付に付け替える処理。</param>
    /// <returns>今の期間に重ねた前年同期の元データ。</returns>
    public static async Task<List<TFact>> LoadPreviousAsync<TFact>(
        ReportPeriod period, Func<ReportPeriod, Task<List<TFact>>> load, Func<TFact, DateOnly, TFact> withDate)
        where TFact : ISummaryFact
    {
        var loaded = await load(PreviousPeriod(period));
        var aligned = new List<TFact>();
        foreach (var fact in loaded)
        {
            var date = ReportPeriod.Align(fact.Date, PreviousYears);

            // 2月29日などで1年ずらすと範囲の外に出る日（前年の2/28が今の2/29始まりの期間より前になる）は、今の期間に重ねない。
            if (date >= period.From && date <= period.To)
            {
                aligned.Add(withDate(fact, date));
            }
        }

        return aligned;
    }

    /// <summary>軸の値で分けるための、日の並び順と表示。</summary>
    /// <param name="date">日付。</param>
    /// <returns>並び順の文字列と表示。</returns>
    public static (string Sort, string Label) Day(DateOnly date)
        => (date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), date.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture));

    /// <summary>軸の値で分けるための、月の並び順と表示。</summary>
    /// <param name="date">日付。</param>
    /// <returns>並び順の文字列と表示。</returns>
    public static (string Sort, string Label) Month(DateOnly date)
        => (date.ToString("yyyy-MM", CultureInfo.InvariantCulture), date.ToString("yyyy/MM", CultureInfo.InvariantCulture));

    /// <summary>
    /// 元データを、1段目（と2段目）の軸の値で分けて、行とまとまりにする。
    /// 金額は今の期間の分、前年同期は前年の分だけを合計する（前年だけにある行は、今の金額が0になる）。
    /// </summary>
    /// <typeparam name="TFact">元データの型。</typeparam>
    /// <typeparam name="TAmounts">金額の型。</typeparam>
    /// <param name="current">今の期間の元データ。</param>
    /// <param name="previous">前年同期の元データ（日付は今の期間に重ねてある。比べないときは空）。</param>
    /// <param name="first">1段目の軸の、並び順と表示を求める処理。</param>
    /// <param name="second">2段目の軸の、並び順と表示を求める処理。2段目がなければ null。</param>
    /// <param name="compare">前年同期と比べるか。</param>
    /// <param name="sum">元データを合計する処理。</param>
    /// <returns>1段目の軸の値ごとのまとまり（並び順）。</returns>
    public static List<SummaryGroup<TAmounts>> Group<TFact, TAmounts>(
        IEnumerable<TFact> current, IEnumerable<TFact> previous,
        Func<TFact, (string Sort, string Label)> first, Func<TFact, (string Sort, string Label)>? second, bool compare,
        Func<IEnumerable<TFact>, TAmounts> sum)
        where TAmounts : ISummaryAmounts
    {
        // 今の分と前年同期の分を、印を付けて1つにまとめて軸で分け、金額は印ごとに合計する。
        // 比べないときは、前年同期の元データが渡されても使わない（前年だけにある軸の値の行を作らない）。
        var tagged = current.Select(f => (Fact: f, IsPrevious: false))
            .Concat(compare ? previous.Select(f => (Fact: f, IsPrevious: true)) : []);

        SummaryRow<TAmounts> Row(string label, IEnumerable<(TFact Fact, bool IsPrevious)> items)
        {
            var list = items.ToList();
            return new(
                label,
                sum(list.Where(i => !i.IsPrevious).Select(i => i.Fact)),
                compare ? sum(list.Where(i => i.IsPrevious).Select(i => i.Fact)).Amount : null);
        }

        return tagged.GroupBy(t => first(t.Fact)).OrderBy(g => g.Key.Sort, StringComparer.Ordinal)
            .Select(g =>
            {
                var group = Row(g.Key.Label, g);
                return new SummaryGroup<TAmounts>(
                    group.Label,
                    group.Amounts,
                    second is null
                        ? []
                        : g.GroupBy(t => second(t.Fact)).OrderBy(r => r.Key.Sort, StringComparer.Ordinal)
                            .Select(r => Row(r.Key.Label, r))
                            .ToList(),
                    group.PreviousAmount);
            })
            .ToList();
    }

    /// <summary>
    /// 集計を CSV にする。表計算ソフトで加工できるように、1段目と2段目の値を別の列にして、小計と合計の行は入れない。
    /// </summary>
    /// <typeparam name="TAmounts">金額の型。</typeparam>
    /// <param name="firstName">1段目の軸の見出し。</param>
    /// <param name="secondName">2段目の軸の見出し。なしは null。</param>
    /// <param name="amountHeaders">金額の列の見出し。</param>
    /// <param name="compare">前年同期の列（前年同期・増減・前年比）を付けるか。</param>
    /// <param name="groups">1段目の軸の値ごとのまとまり。</param>
    /// <param name="amountCells">金額から、金額の列の値（CSV の書式）を作る処理。</param>
    /// <returns>CSV の中身。</returns>
    public static byte[] ToCsv<TAmounts>(
        string firstName, string? secondName, IReadOnlyList<string> amountHeaders, bool compare,
        IEnumerable<SummaryGroup<TAmounts>> groups, Func<TAmounts, string[]> amountCells)
        where TAmounts : ISummaryAmounts
    {
        string[] header =
        [
            firstName,
            .. secondName is null ? [] : (string[])[secondName],
            .. amountHeaders,
            .. compare ? (string[])["前年同期", "増減", "前年比（%）"] : [],
        ];

        string[] Cells(TAmounts amounts, decimal? previous, decimal? difference, decimal? ratio) =>
        [
            .. amountCells(amounts),
            .. compare ? (string[])[Csv.Number(previous), Csv.Number(difference), Csv.Number(SummaryComparison.Percent(ratio))] : [],
        ];

        var lines = groups.SelectMany(g => secondName is null
            ? [(string[])[Csv.Text(g.Label), .. Cells(g.Amounts, g.PreviousAmount, g.Difference, g.Ratio)]]
            : g.Rows.Select(r => (string[])[Csv.Text(g.Label), Csv.Text(r.Label), .. Cells(r.Amounts, r.PreviousAmount, r.Difference, r.Ratio)]));
        return Csv.Write(new[] { header }.Concat(lines));
    }
}
