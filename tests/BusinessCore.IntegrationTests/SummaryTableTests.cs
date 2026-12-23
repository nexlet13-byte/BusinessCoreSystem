using BusinessCore.Application.Reports;

namespace BusinessCore.IntegrationTests;

/// <summary>集計の表（画面と PDF が同じ内容を出すための、売上集計・入金集計の共通の表）の確認。</summary>
public class SummaryTableTests
{
    private static readonly DateOnly From = new(2026, 12, 1);
    private static readonly DateOnly To = new(2026, 12, 31);

    private static SummaryGroup<ReceiptSummaryAmounts> Group(string label, int count, decimal amount, decimal? previous = null, params SummaryRow<ReceiptSummaryAmounts>[] rows)
        => new(label, new(count, amount), rows, previous);

    private static ReceiptSummaryModel Receipt(
        IReadOnlyList<SummaryGroup<ReceiptSummaryAmounts>> groups, ReceiptSummaryAmounts total, ReceiptSummaryAxis? second = null,
        DateOnly? from = null, ReportPeriod? previousPeriod = null, decimal? previousAmount = null)
        => new(from ?? From, To, "担当者：E001", ReceiptSummaryAxis.Customer, second, groups, total, previousPeriod, previousAmount);

    [Fact]
    public void 一段の表は明細の行と合計を出し小計の行は作らない()
    {
        var model = Receipt([Group("C1 A社", 2, 1_500m), Group("C2 B社", 1, -300m)], new(3, 1_200m));

        var table = model.ToTable();

        Assert.Equal(("receiptSummary", "入金集計", "入金日", "入金", "請求先別"), (table.Id, table.ReportName, table.DateName, table.Noun, table.Title));
        Assert.Equal(["請求先"], table.LabelHeadings);
        Assert.Equal(["件数", "入金額"], table.Columns.Select(c => c.Heading));
        Assert.Equal(2, table.Rows.Count);
        Assert.All(table.Rows, r => Assert.Equal(SummaryRowKind.Body, r.Kind));
        Assert.Equal(["C1 A社"], table.Rows[0].Labels);
        Assert.Equal(["2", "1,500"], table.Rows[0].Cells.Select(c => c.Text));
        Assert.Equal(["3", "1,200"], table.TotalCells.Select(c => c.Text));
        Assert.Equal(3, table.ColumnCount);
        Assert.False(table.IsEmpty);
        Assert.False(table.Compare);
        Assert.Equal("この条件の入金はありません。", table.EmptyMessage);
        Assert.Equal("担当者：E001", table.Conditions);
    }

    [Fact]
    public void マイナスの入金額だけが画面とPDFで赤字になる()
    {
        var table = Receipt([Group("C1", 1, -300m), Group("C2", 1, 300m)], new(2, 0m)).ToTable();

        var negative = table.Rows[0].Cells;
        Assert.False(negative[0].RedOnScreen || negative[0].RedInPdf);
        Assert.True(negative[1].RedOnScreen);
        Assert.True(negative[1].RedInPdf);
        Assert.False(table.Rows[1].Cells[1].RedOnScreen);
        Assert.False(table.TotalCells[1].RedOnScreen);
    }

    [Fact]
    public void 二段の表は明細の後に1段目ごとの小計の行を出す()
    {
        var rows = new[] { new SummaryRow<ReceiptSummaryAmounts>("振込", new(1, 1_000m)), new SummaryRow<ReceiptSummaryAmounts>("現金", new(1, 500m)) };
        var model = Receipt([Group("C1 A社", 2, 1_500m, null, rows)], new(2, 1_500m), ReceiptSummaryAxis.Category);

        var table = model.ToTable();

        Assert.Equal(["請求先", "区分"], table.LabelHeadings);
        Assert.Equal("請求先別・区分別", table.Title);
        Assert.Equal(
            [(SummaryRowKind.Body, 2), (SummaryRowKind.Body, 2), (SummaryRowKind.Subtotal, 1)],
            table.Rows.Select(r => (r.Kind, r.Labels.Count)));
        Assert.Equal(["C1 A社", "振込"], table.Rows[0].Labels);
        Assert.Equal(["C1 A社　小計"], table.Rows[2].Labels);
        Assert.Equal(["2", "1,500"], table.Rows[2].Cells.Select(c => c.Text));
        Assert.Equal(4, table.ColumnCount);
    }

    [Fact]
    public void 比べるときは前年同期と増減と前年比の列を足し増減のマイナスは画面だけ赤字にする()
    {
        var previous = new ReportPeriod(new(2025, 12, 1), new(2025, 12, 31));
        var model = Receipt(
            [Group("up", 1, 150m, 100m), Group("down", 1, 50m, 200m), Group("new", 1, 30m, null), Group("zero", 1, 30m, 0m)],
            new(4, 260m), previousPeriod: previous, previousAmount: 300m);

        var table = model.ToTable();

        Assert.True(table.Compare);
        Assert.Equal(["件数", "入金額", "前年同期", "増減", "前年比"], table.Columns.Select(c => c.Heading));
        // 桁数の少ない列（件数・前年比）だけが、PDF で狭くなる列。
        Assert.Equal([true, false, false, false, true], table.Columns.Select(c => c.Narrow));
        Assert.Equal(["1", "150", "100", "+50", "150.0%"], table.Rows[0].Cells.Select(c => c.Text));
        var down = table.Rows[1].Cells;
        Assert.Equal(["1", "50", "200", "-150", "25.0%"], down.Select(c => c.Text));
        Assert.True(down[3].RedOnScreen);
        Assert.False(down[3].RedInPdf);
        // 前年同期の値がない行は 0、前年同期が0の行は前年比を比べられないので「－」。
        Assert.Equal("0", table.Rows[2].Cells[2].Text);
        Assert.Equal("－", table.Rows[3].Cells[4].Text);
        Assert.Equal(["4", "260", "300", "-40", "86.7%"], table.TotalCells.Select(c => c.Text));
    }

    [Fact]
    public void 開始日が2月29日の売上集計と入金集計は前年同期の注記を持つ()
    {
        var previous = new ReportPeriod(new(2027, 2, 28), new(2027, 3, 31));
        var leap = Receipt([], new(0, 0m), from: new(2028, 2, 29), previousPeriod: previous, previousAmount: 0m).ToTable();
        Assert.Equal("入金日の開始が2月29日のため、前年の2月28日の入金は前年同期に含みません。", leap.LeapNote);

        // 比べないとき、開始日が2月29日でなければ注記はない。
        Assert.Null(Receipt([], new(0, 0m), from: new(2028, 2, 29)).ToTable().LeapNote);
        Assert.Null(Receipt([], new(0, 0m), previousPeriod: previous, previousAmount: 0m).ToTable().LeapNote);

        // 売上集計も、同じ条件で同じ注記を出す（呼び名だけが「売上」になる）。
        var sales = new SalesSummaryModel(
            new(2028, 2, 29), To, string.Empty, SalesSummaryAxis.Day, null, [], new(0, null, 0m, 0m), true, false, previous, 0m);
        Assert.True(sales.PreviousStartsAfterHeading);
        Assert.Equal("売上日の開始が2月29日のため、前年の2月28日の売上は前年同期に含みません。", sales.ToTable().LeapNote);
        Assert.Null(new SalesSummaryModel(
            new(2028, 2, 29), To, string.Empty, SalesSummaryAxis.Day, null, [], new(0, null, 0m, 0m), true, false).ToTable().LeapNote);
    }

    [Fact]
    public void 行がないと空の表になり案内は集計するものの名前で出す()
    {
        var table = Receipt([], new(0, 0m)).ToTable();

        Assert.True(table.IsEmpty);
        Assert.Empty(table.Rows);
        Assert.Equal(["0", "0"], table.TotalCells.Select(c => c.Text));
    }

    [Theory]
    [InlineData(true, false, "伝票数,売上（税抜）,消費税,売上（税込）", "伝票数,売上（税抜）,消費税,売上（税込）", "伝票数,税抜売上,消費税,税込売上")]
    [InlineData(false, true, "伝票数,数量（基本単位）,売上（税抜）", "伝票数,数量,売上（税抜）", "伝票数,数量,税抜売上")]
    public void 売上集計の列は数量と税の有無で変わり前年同期ではPDFの見出しが短くなる(
        bool showsTax, bool showsQuantity, string screen, string pdfPlain, string pdfCompare)
    {
        SalesSummaryModel Build(bool compare) => new(
            From, To, string.Empty, SalesSummaryAxis.Customer, null,
            [new SummaryGroup<SalesSummaryAmounts>("C1", new(2, showsQuantity ? 3m : null, 1_000m, 100m), [], compare ? 800m : null)],
            new(2, showsQuantity ? 3m : null, 1_000m, 100m), showsTax, showsQuantity,
            compare ? new ReportPeriod(new(2025, 12, 1), new(2025, 12, 31)) : null, compare ? 800m : null);

        var plain = Build(false).ToTable();
        Assert.Equal(screen.Split(','), plain.Columns.Select(c => c.Heading));
        Assert.Equal(pdfPlain.Split(','), plain.Columns.Select(c => c.PdfHeading));

        var compared = Build(true).ToTable();
        // 画面の見出しは変わらず、PDF の見出しだけが、前年同期の列があるときに短くなる。
        Assert.Equal(screen.Split(',').Concat(["前年同期", "増減", "前年比"]), compared.Columns.Select(c => c.Heading));
        Assert.Equal(pdfCompare.Split(',').Concat(["前年同期", "増減", "前年比"]), compared.Columns.Select(c => c.PdfHeading));
        Assert.Equal("salesSummary", plain.Id);
        Assert.Equal("この条件の売上はありません。", plain.EmptyMessage);
    }

    [Fact]
    public void 売上集計のマスは数量の小数と税込を出し商品が複数の行の数量は横線にする()
    {
        var model = new SalesSummaryModel(
            From, To, string.Empty, SalesSummaryAxis.Customer, null,
            [
                new SummaryGroup<SalesSummaryAmounts>("one", new(1, 2.5m, 1_000m, 0m), []),
                new SummaryGroup<SalesSummaryAmounts>("many", new(1, null, 2_000m, 0m), []),
            ],
            new(2, null, 3_000m, 0m), false, true);

        var table = model.ToTable();

        Assert.Equal(["1", "2.5", "1,000"], table.Rows[0].Cells.Select(c => c.Text));
        Assert.Equal(["1", "－", "2,000"], table.Rows[1].Cells.Select(c => c.Text));
        // 売上の金額は、マイナスでも赤字にしない（入金額だけ赤字）。
        var negative = new SalesSummaryModel(
            From, To, string.Empty, SalesSummaryAxis.Day, null, [new SummaryGroup<SalesSummaryAmounts>("d", new(1, null, -5m, 0m), [])], new(1, null, -5m, 0m), true, false);
        Assert.All(negative.ToTable().Rows[0].Cells, c => Assert.False(c.RedOnScreen || c.RedInPdf));
    }

    [Fact]
    public void 二段で1段目が複数なら小計は各まとまりの後に入り前年の値は行と小計で取り違えない()
    {
        SummaryRow<ReceiptSummaryAmounts> R(string label, decimal amount, decimal previous) => new(label, new(1, amount), previous);
        var model = Receipt(
            [
                Group("G1", 2, 1_000m, 900m, R("a", 600m, 600m), R("b", 400m, 300m)),
                Group("G2", 1, 50m, 10m, R("c", 50m, 10m)),
            ],
            new(3, 1_050m), ReceiptSummaryAxis.Category,
            previousPeriod: new ReportPeriod(new(2025, 12, 1), new(2025, 12, 31)), previousAmount: 910m);

        var table = model.ToTable();

        Assert.Equal(
            [SummaryRowKind.Body, SummaryRowKind.Body, SummaryRowKind.Subtotal, SummaryRowKind.Body, SummaryRowKind.Subtotal],
            table.Rows.Select(r => r.Kind));
        // 前年同期の列（3列目）は、明細の行はその行の分、小計の行はまとまりの分。
        Assert.Equal(["600", "300", "900", "10", "10"], table.Rows.Select(r => r.Cells[2].Text));
        Assert.Equal(["G2　小計"], table.Rows[4].Labels);
    }

    [Fact]
    public void 増減が0なら赤字にせず前年同期がないなら増減は空にする()
    {
        var previous = new ReportPeriod(new(2025, 12, 1), new(2025, 12, 31));
        var table = Receipt([Group("same", 1, 100m, 100m), Group("none", 1, 100m, null)], new(2, 200m), previousPeriod: previous, previousAmount: 100m).ToTable();

        Assert.Equal(new SummaryCell("0"), table.Rows[0].Cells[3]);
        Assert.Equal(new SummaryCell(string.Empty), table.Rows[1].Cells[3]);
    }

    [Fact]
    public void 合計と小計の入金額がマイナスのときも赤字になり増減の文字は入金額と同じでも赤字にならない()
    {
        // 前年同期が0で、増減の文字が入金額と同じ "-300" になる行。赤字なのは入金額のマスだけで、増減は画面だけ。
        var previous = new ReportPeriod(new(2025, 12, 1), new(2025, 12, 31));
        var model = Receipt([Group("x", 1, -300m, 0m)], new(1, -300m), previousPeriod: previous, previousAmount: 0m);

        var cells = model.ToTable().Rows[0].Cells;

        Assert.Equal(new SummaryCell("-300", true, true), cells[1]);
        Assert.Equal(new SummaryCell("-300", RedOnScreen: true), cells[3]);
        Assert.Equal(new SummaryCell("-300", true, true), model.ToTable().TotalCells[1]);
    }

    [Fact]
    public void 表は日付と前年同期の期間と条件をそのまま持つ()
    {
        var previous = new ReportPeriod(new(2025, 12, 1), new(2025, 12, 31));

        var table = Receipt([], new(0, 0m), previousPeriod: previous, previousAmount: 0m).ToTable();

        Assert.Equal((From, To, previous), (table.From, table.To, table.PreviousPeriod));
    }

    [Fact]
    public void 売上集計は税を出すときに税と税込を正しい列に入れ数量と税の組み合わせで列が変わる()
    {
        SalesSummaryModel Build(bool tax, bool quantity, bool compare) => new(
            From, To, string.Empty, SalesSummaryAxis.Customer, null,
            [new SummaryGroup<SalesSummaryAmounts>("C1", new(2, quantity ? 3m : null, 1_000m, 100m), [], compare ? 800m : null)],
            new(2, quantity ? 3m : null, 1_000m, 100m), tax, quantity,
            compare ? new ReportPeriod(new(2025, 12, 1), new(2025, 12, 31)) : null, compare ? 800m : null);

        var both = Build(true, true, false).ToTable();
        Assert.Equal(["伝票数", "数量（基本単位）", "売上（税抜）", "消費税", "売上（税込）"], both.Columns.Select(c => c.Heading));
        Assert.Equal(["2", "3", "1,000", "100", "1,100"], both.Rows[0].Cells.Select(c => c.Text));

        var neither = Build(false, false, false).ToTable();
        Assert.Equal(["伝票数", "売上（税抜）"], neither.Columns.Select(c => c.Heading));
        Assert.Equal(["2", "1,000"], neither.Rows[0].Cells.Select(c => c.Text));

        // 桁数の少ない列（伝票数・前年比）だけが、前年同期のとき PDF で狭くなる列。
        var compared = Build(false, true, true).ToTable();
        Assert.Equal([true, false, false, false, false, true], compared.Columns.Select(c => c.Narrow));
    }
}
