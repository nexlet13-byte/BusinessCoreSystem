using System.Text;
using BusinessCore.Application.Common;
using BusinessCore.Application.Reports;
using BusinessCore.Domain.Common;

namespace BusinessCore.IntegrationTests;

/// <summary>売上集計と入金集計に共通する部品（条件の確認・前年同期の重ね合わせ・軸での分け方・CSV）の確認。</summary>
public class SummaryBuilderTests
{
    private static readonly DateOnly D1 = new(2026, 12, 1);

    [Theory]
    [InlineData("売上日")]
    [InlineData("入金日")]
    public void 条件の誤りは日付の呼び名つきのメッセージになる(string dateName)
    {
        static DomainException Fail(Action action) => Assert.Throws<DomainException>(action);

        Assert.Equal(
            $"{dateName}の開始は、終了以前の日付にしてください。",
            Fail(() => SummaryBuilder.Validate(dateName, new(2026, 12, 2), new(2026, 12, 1), SalesSummaryAxis.Day, null, false)).Message);
        Assert.Equal(
            "軸の指定が正しくありません。",
            Fail(() => SummaryBuilder.Validate(dateName, D1, D1, (SalesSummaryAxis)99, null, false)).Message);
        Assert.Equal(
            "軸の指定が正しくありません。",
            Fail(() => SummaryBuilder.Validate(dateName, D1, D1, SalesSummaryAxis.Day, (SalesSummaryAxis)99, false)).Message);
        Assert.Equal(
            "1段目と2段目には、別の軸を選んでください。",
            Fail(() => SummaryBuilder.Validate(dateName, D1, D1, SalesSummaryAxis.Day, SalesSummaryAxis.Day, false)).Message);
        Assert.Equal(
            $"前年同期と比べられる{dateName}の範囲を指定してください。",
            Fail(() => SummaryBuilder.Validate(dateName, new(1, 1, 1), new(1, 12, 1), SalesSummaryAxis.Day, null, true)).Message);
    }

    [Fact]
    public void 正しい条件は通り前年同期は2年目から比べられる()
    {
        SummaryBuilder.Validate("売上日", D1, D1, SalesSummaryAxis.Day, SalesSummaryAxis.Month, true);
        SummaryBuilder.Validate("入金日", D1, D1, ReceiptSummaryAxis.Customer, null, false);
        // 1年目（西暦2年以降）なら前年（西暦1年）があるので比べられる。1年始まりだけが比べられない。
        SummaryBuilder.Validate("売上日", new(2, 1, 1), new(2, 12, 1), SalesSummaryAxis.Day, null, true);
    }

    [Fact]
    public void 前年同期の条件は西暦1年の通常の検索を止めず開始日の年で判断する()
    {
        // 比べないなら、西暦1年でも通る（compare の判断を消すと落ちる）。
        SummaryBuilder.Validate("売上日", new(1, 1, 1), new(1, 12, 31), SalesSummaryAxis.Day, null, false);

        // 開始日が西暦1年なら、終了日が2年でも前年がないので比べられない（終了日の年で判断すると通ってしまう）。
        var ex = Assert.Throws<DomainException>(
            () => SummaryBuilder.Validate("売上日", new(1, 12, 1), new(2, 1, 31), SalesSummaryAxis.Day, null, true));
        Assert.Equal("前年同期と比べられる売上日の範囲を指定してください。", ex.Message);
    }

    [Fact]
    public async Task 前年同期の読み込みには1年前の期間を渡し日付を1年進める()
    {
        var period = new ReportPeriod(new(2028, 3, 1), new(2028, 3, 31));
        ReportPeriod? asked = null;

        var loaded = await SummaryBuilder.LoadPreviousAsync(
            period,
            p =>
            {
                asked = p;
                return Task.FromResult(new List<TestFact> { new(new(2027, 3, 1), "始まり"), new(new(2027, 3, 31), "終わり"), new(new(2027, 4, 1), "範囲の外") });
            },
            (f, date) => f with { Date = date });

        Assert.Equal(new ReportPeriod(new(2027, 3, 1), new(2027, 3, 31)), asked);
        // 範囲の外（進めると4/1になる日）は捨てる。始まりと終わりの日は残る。
        Assert.Equal([new DateOnly(2028, 3, 1), new DateOnly(2028, 3, 31)], loaded.Select(f => f.Date));
        Assert.Equal(["始まり", "終わり"], loaded.Select(f => f.Name));
    }

    [Fact]
    public async Task 前年の閏日は2月28日に重なり開始日が閏日の期間では前年の2月28日は捨てる()
    {
        // 2024/02/29（閏日）は、1年進めると 2025/02/28 になる。
        var leap = await SummaryBuilder.LoadPreviousAsync(
            new ReportPeriod(new(2025, 2, 1), new(2025, 3, 1)),
            _ => Task.FromResult(new List<TestFact> { new(new(2024, 2, 29), "閏日") }),
            (f, date) => f with { Date = date });
        Assert.Equal(new DateOnly(2025, 2, 28), Assert.Single(leap).Date);

        // 開始日が 2028/02/29 の期間は、前年の 2027/02/28 が 2028/02/28 になって期間の外に出る。
        var start = await SummaryBuilder.LoadPreviousAsync(
            new ReportPeriod(new(2028, 2, 29), new(2028, 3, 31)),
            _ => Task.FromResult(new List<TestFact> { new(new(2027, 2, 28), "落ちる"), new(new(2027, 3, 1), "残る") }),
            (f, date) => f with { Date = date });
        Assert.Equal("残る", Assert.Single(start).Name);
    }

    [Fact]
    public void 軸で分けた行は並び順どおりで値のない行が最後に来る()
    {
        // 入力を並び順と違う順にして、並べ替えが効いていることを確かめる。
        List<TestFact> now =
        [
            new(new(2026, 12, 3), "c", 3m), new(new(2026, 12, 1), "none", 1m, true), new(new(2026, 12, 2), "a", 2m), new(new(2026, 12, 3), "a", 4m),
        ];

        var groups = SummaryBuilder.Group(now, [], f => SummaryBuilder.Day(f.Date), null, false, Sum);

        Assert.Equal(["2026/12/01", "2026/12/02", "2026/12/03"], groups.Select(g => g.Label));
        Assert.Equal([1m, 2m, 7m], groups.Select(g => g.Amounts.Amount));

        var byName = SummaryBuilder.Group(
            now, [], f => f.Flag ? (SummaryBuilder.LastKey, "なし") : (f.Name, f.Name), null, false, Sum);
        Assert.Equal(["a", "c", "なし"], byName.Select(g => g.Label));
    }

    [Fact]
    public void 並べ替えは表示でなく並び順の文字列で行い大文字は小文字より前に来る()
    {
        // 並び順の文字列と表示の順が逆になる組。LastKey は最後、"B" は "a" より前（Ordinal）。
        List<TestFact> now =
        [
            new(D1, "last", 1m, true, "A"), new(D1, "second", 1m, false, "b"), new(D1, "first", 1m, false, "a"), new(D1, "upper", 1m, false, "B"),
        ];
        (string Sort, string Label) Key(string sort, string label) => (sort, label);
        var labels = new Dictionary<string, (string Sort, string Label)>
        {
            ["last"] = Key(SummaryBuilder.LastKey, "A"),
            ["second"] = Key("b", "Y"),
            ["first"] = Key("a", "Z"),
            ["upper"] = Key("B", "W"),
        };

        // 1段目で分ける。
        var firstLevel = SummaryBuilder.Group(now, [], f => labels[f.Name], null, false, Sum);
        Assert.Equal(["W", "Z", "Y", "A"], firstLevel.Select(g => g.Label));

        // 2段目で分ける（1段目は全部同じ値）。
        var secondLevel = SummaryBuilder.Group(now, [], _ => ("g", "g"), f => labels[f.Name], false, Sum);
        Assert.Equal(["W", "Z", "Y", "A"], Assert.Single(secondLevel).Rows.Select(r => r.Label));
    }

    [Fact]
    public void 比べないときは前年同期の元データが渡されても行を増やさない()
    {
        List<TestFact> now = [new(D1, "a", 100m)];
        List<TestFact> before = [new(D1, "a", 60m), new(D1, "onlyBefore", 9m)];

        var groups = SummaryBuilder.Group(now, before, f => (f.Name, f.Name), null, false, Sum);

        var only = Assert.Single(groups);
        Assert.Equal("a", only.Label);
        Assert.Null(only.PreviousAmount);
    }

    [Fact]
    public void 一段なら行は空で前年の金額はまとまりに入り比べないときは前年の値がない()
    {
        List<TestFact> now = [new(D1, "a", 100m)];
        List<TestFact> before = [new(D1, "a", 60m)];

        var compared = Assert.Single(SummaryBuilder.Group(now, before, f => (f.Name, f.Name), null, true, Sum));
        Assert.Empty(compared.Rows);
        Assert.Equal(100m, compared.Amounts.Amount);
        Assert.Equal(60m, compared.PreviousAmount);
        Assert.Equal(40m, compared.Difference);
        Assert.Equal(100m / 60m, compared.Ratio);

        var plain = Assert.Single(SummaryBuilder.Group(now, [], f => (f.Name, f.Name), null, false, Sum));
        Assert.Null(plain.PreviousAmount);
        Assert.Null(plain.Difference);
        Assert.Null(plain.Ratio);
    }

    [Fact]
    public void 前年だけの行は今の金額が0で出て前年の分は今の金額に混ざらない()
    {
        List<TestFact> now = [new(D1, "a", 100m, false, "x")];
        List<TestFact> before = [new(D1, "a", 70m, false, "x"), new(D1, "a", 5m, false, "y"), new(D1, "b", 9m, false, "x")];

        var groups = SummaryBuilder.Group(
            now, before, f => (f.Name, f.Name), f => (f.Sub, f.Sub), true, Sum);

        Assert.Equal(["a", "b"], groups.Select(g => g.Label));
        var a = groups[0];
        Assert.Equal((100m, 75m), (a.Amounts.Amount, a.PreviousAmount));
        Assert.Equal(["x", "y"], a.Rows.Select(r => r.Label));
        // 前年だけの行（a の y）は今の金額0、前年だけのまとまり（b）も今の金額0。
        Assert.Equal([100m, 0m], a.Rows.Select(r => r.Amounts.Amount));
        Assert.Equal([70m, 5m], a.Rows.Select(r => r.PreviousAmount ?? -1m));
        var b = groups[1];
        Assert.Equal((0m, 9m), (b.Amounts.Amount, b.PreviousAmount));
        // 前年同期が0より大きく今が0なので、前年比は0。
        Assert.Equal(0m, b.Ratio);
    }

    [Fact]
    public void CSVは1段目と2段目を別の列にして前年同期の列を足す()
    {
        var groups = new List<SummaryGroup<TestAmounts>>
        {
            new("A,1", new(150m), [new SummaryRow<TestAmounts>("x", new(150m), 100m)], 100m),
        };

        var lines = Lines(SummaryBuilder.ToCsv("軸1", "軸2", ["金額"], true, groups, a => [Csv.Number(a.Amount)]));

        Assert.Equal("軸1,軸2,金額,前年同期,増減,前年比（%）", lines[0]);
        // カンマを含む表示は、引用符で囲まれる。
        Assert.Equal("\"A,1\",x,150,100,50,150", lines[1]);
    }

    [Fact]
    public void CSVの一段は行にまとまりの値を出し比較なしでは前年同期の列を出さない()
    {
        var groups = new List<SummaryGroup<TestAmounts>> { new("A", new(150m), [], null) };

        var lines = Lines(SummaryBuilder.ToCsv("軸1", null, ["金額"], false, groups, a => [Csv.Number(a.Amount)]));

        Assert.Equal(["軸1,金額", "A,150"], lines);
    }

    [Fact]
    public void CSVは増減がマイナスでも出て前年比が比べられないときは空になる()
    {
        var groups = new List<SummaryGroup<TestAmounts>>
        {
            new("down", new(50m), [], 200m),
            new("zero", new(30m), [], 0m),
            new("negative", new(30m), [], -10m),
        };

        var lines = Lines(SummaryBuilder.ToCsv("軸", null, ["金額"], true, groups, a => [Csv.Number(a.Amount)]));

        Assert.Equal("down,50,200,-150,25", lines[1]);
        // 前年同期が0、またはマイナスのときは、前年比を比べられないので空。
        Assert.Equal("zero,30,0,30,", lines[2]);
        Assert.Equal("negative,30,-10,40,", lines[3]);
    }

    [Fact]
    public void CSVの表示は式として実行されない形にする()
    {
        var oneLevel = new List<SummaryGroup<TestAmounts>> { new("=A", new(150m), [], null) };
        Assert.Equal(["軸1,金額", "'=A,150"], Lines(SummaryBuilder.ToCsv("軸1", null, ["金額"], false, oneLevel, a => [Csv.Number(a.Amount)])));

        var twoLevel = new List<SummaryGroup<TestAmounts>>
        {
            new("+G", new(150m), [new SummaryRow<TestAmounts>("-x", new(150m), 100m)], 100m),
            new("@H", new(1m), [new SummaryRow<TestAmounts>("@y", new(1m))], null),
        };
        var lines = Lines(SummaryBuilder.ToCsv("軸1", "軸2", ["金額"], true, twoLevel, a => [Csv.Number(a.Amount)]));
        Assert.Equal("'+G,'-x,150,100,50,150", lines[1]);
        Assert.Equal("'@H,'@y,1,,,", lines[2]);
    }

    /// <summary>CSV のバイト列を、BOM を除いた行の一覧にする。</summary>
    private static string[] Lines(byte[] csv)
        => Encoding.UTF8.GetString(csv).TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

    /// <summary>テスト用の合計。</summary>
    private static TestAmounts Sum(IEnumerable<TestFact> facts) => new(facts.Sum(f => f.Amount));

    /// <summary>テスト用の金額。</summary>
    /// <param name="Amount">金額。</param>
    private sealed record TestAmounts(decimal Amount) : ISummaryAmounts;

    /// <summary>テスト用の元データ。</summary>
    /// <param name="Date">日付。</param>
    /// <param name="Name">1段目の値。</param>
    /// <param name="Amount">金額。</param>
    /// <param name="Flag">値がない行（並びの最後に置く行）か。</param>
    /// <param name="Sub">2段目の値。</param>
    private sealed record TestFact(DateOnly Date, string Name, decimal Amount = 0m, bool Flag = false, string Sub = "") : ISummaryFact;
}
