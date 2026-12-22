using BusinessCore.Application.Reports;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace BusinessCore.Infrastructure.Reports;

/// <summary>集計（売上集計・入金集計）の PDF（A4縦）を、画面と同じ表（<see cref="SummaryTable"/>）から作る共通の処理。</summary>
internal static class SummaryPdfRenderer
{
    /// <summary>集計の表を PDF にする。</summary>
    /// <param name="table">集計の表。</param>
    /// <returns>PDF のバイト列。</returns>
    public static byte[] Render(SummaryTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        ReportParts.Initialize();
        return Document.Create(document => document.Page(page => Compose(page, table))).GeneratePdf();
    }

    /// <summary>ページの内容を組み立てる。</summary>
    /// <param name="page">ページ。</param>
    /// <param name="table">集計の表。</param>
    private static void Compose(PageDescriptor page, SummaryTable table)
    {
        page.Size(PageSizes.A4);
        page.Margin(24);
        page.DefaultTextStyle(style => style.FontFamily(ReportParts.FontName).FontSize(8));

        page.Header().PaddingBottom(6).Column(column =>
        {
            column.Item().Row(row =>
            {
                row.RelativeItem().Text($"{table.ReportName}（{table.Title}）").FontSize(14).Bold();
                row.ConstantItem(200).AlignRight().AlignBottom()
                    .Text($"{table.DateName} {table.From:yyyy年M月d日}〜{table.To:yyyy年M月d日}").FontSize(9);
            });
            if (table.PreviousPeriod is { } previous)
            {
                column.Item().AlignRight().Text($"前年同期 {previous.From:yyyy年M月d日}〜{previous.To:yyyy年M月d日}").FontSize(9);
                if (table.LeapNote is { } note)
                {
                    column.Item().AlignRight().Text(note).FontSize(8);
                }
            }

            if (table.Conditions.Length > 0)
            {
                column.Item().Text(table.Conditions);
            }
        });

        var labels = table.LabelHeadings.Count;
        page.Content().Table(pdf =>
        {
            pdf.ColumnsDefinition(columns =>
            {
                for (var i = 0; i < labels; i++)
                {
                    // 比較の列が増えると金額の列が狭くなって見出しが折り返すので、そのときだけ軸の列を狭くする。
                    columns.RelativeColumn(table.Compare ? 1.7f : 3);
                }

                foreach (var column in table.Columns)
                {
                    // 比較のときは、桁数の少ない列（件数・伝票数・前年比）を狭くして、金額の列（符号付きの増減を含む）を広げる。
                    columns.RelativeColumn(table.Compare && column.Narrow ? 0.55f : 1);
                }
            });

            // 見出しは、各ページの先頭に繰り返す。
            pdf.Header(header =>
            {
                foreach (var heading in table.LabelHeadings)
                {
                    header.Cell().Element(ReportParts.HeadingCell).Text(heading);
                }

                foreach (var column in table.Columns)
                {
                    header.Cell().Element(ReportParts.HeadingCell).AlignRight().Text(column.PdfHeading);
                }
            });

            foreach (var row in table.Rows)
            {
                var subtotal = row.Kind == SummaryRowKind.Subtotal;
                Func<IContainer, IContainer> style = subtotal ? ReportParts.SubtotalCell : ReportParts.BodyCell;
                if (subtotal)
                {
                    pdf.Cell().ColumnSpan((uint)labels).Element(style).Text(row.Labels[0]).Bold();
                }
                else
                {
                    foreach (var label in row.Labels)
                    {
                        pdf.Cell().Element(style).Text(label);
                    }
                }

                Cells(pdf, row.Cells, style, bold: subtotal);
            }

            pdf.Cell().ColumnSpan((uint)labels).Element(ReportParts.GrandTotalCell).Text(table.IsEmpty ? "該当なし" : "合計").Bold();
            Cells(pdf, table.TotalCells, ReportParts.GrandTotalCell, bold: true);
        });

        ReportParts.PageNumberFooter(page);
    }

    /// <summary>金額の列を描く。</summary>
    /// <param name="pdf">表。</param>
    /// <param name="cells">金額の列のマス。</param>
    /// <param name="style">マスの装飾。</param>
    /// <param name="bold">太字にするか。</param>
    private static void Cells(TableDescriptor pdf, IReadOnlyList<SummaryCell> cells, Func<IContainer, IContainer> style, bool bold)
    {
        foreach (var cell in cells)
        {
            var text = pdf.Cell().Element(style).AlignRight().Text(cell.Text);
            if (bold)
            {
                text.Bold();
            }

            if (cell.RedInPdf)
            {
                text.FontColor(Colors.Red.Medium);
            }
        }
    }
}
