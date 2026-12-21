using BusinessCore.Application.Reports;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace BusinessCore.Infrastructure.Reports;

/// <summary>売上明細一覧の PDF（A4横）。</summary>
public sealed class SalesDetailListRenderer : ISalesDetailListRenderer
{
    /// <summary>明細の列の数（売上日、伝票番号、行、得意先、商品、区分、数量、単位、単価、金額、税区分、備考）。</summary>
    private const uint ColumnCount = 12;

    /// <summary>小計・合計の見出しが占める列の数（数量の列の手前まで）。</summary>
    private const uint LabelColumns = 6;

    /// <inheritdoc/>
    public byte[] Render(SalesDetailListModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        ReportParts.Initialize();
        return Document.Create(document => document.Page(page => Compose(page, model))).GeneratePdf();
    }

    /// <summary>ページの内容を組み立てる。</summary>
    /// <param name="page">ページ。</param>
    /// <param name="model">一覧の内容。</param>
    private static void Compose(PageDescriptor page, SalesDetailListModel model)
    {
        page.Size(PageSizes.A4.Landscape());
        page.Margin(24);
        page.DefaultTextStyle(style => style.FontFamily(ReportParts.FontName).FontSize(8));

        page.Header().PaddingBottom(6).Column(column =>
        {
            column.Item().Row(row =>
            {
                row.RelativeItem().Text($"売上明細一覧（{SalesDetailListModel.SortName(model.Sort)}）").FontSize(14).Bold();
                row.ConstantItem(220).AlignRight().AlignBottom()
                    .Text($"売上日 {model.From:yyyy年M月d日}〜{model.To:yyyy年M月d日}").FontSize(9);
            });
            if (model.Conditions.Length > 0)
            {
                column.Item().Text(model.Conditions);
            }
        });

        page.Content().Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.RelativeColumn(1.2f); // 売上日
                columns.RelativeColumn(1.6f); // 伝票番号
                columns.RelativeColumn(0.5f); // 行
                columns.RelativeColumn(2.6f); // 得意先
                columns.RelativeColumn(2.6f); // 商品
                columns.RelativeColumn(0.9f); // 区分
                columns.RelativeColumn(1f); // 数量
                columns.RelativeColumn(0.7f); // 単位
                columns.RelativeColumn(1.1f); // 単価
                columns.RelativeColumn(1.3f); // 金額
                columns.RelativeColumn(1f); // 税区分
                columns.RelativeColumn(1.3f); // 備考
            });

            // 見出しは、各ページの先頭に繰り返す。
            table.Header(header =>
            {
                string[] left = ["売上日", "伝票番号", "行", "得意先", "商品", "区分"];
                foreach (var heading in left)
                {
                    header.Cell().Element(ReportParts.HeadingCell).Text(heading);
                }

                string[] right = ["数量", "単位", "単価", "金額（税抜）"];
                foreach (var heading in right)
                {
                    header.Cell().Element(ReportParts.HeadingCell).AlignRight().Text(heading);
                }

                header.Cell().Element(ReportParts.HeadingCell).Text("税区分");
                header.Cell().Element(ReportParts.HeadingCell).Text("備考");
            });

            foreach (var entry in model.Entries)
            {
                if (entry.Line is { } line)
                {
                    DetailRow(table, line);
                }
                else
                {
                    SubtotalRow(table, entry);
                }
            }

            var total = model.Total;
            table.Cell().ColumnSpan(LabelColumns).Element(ReportParts.GrandTotalCell)
                .Text(model.IsEmpty ? "該当なし" : $"合計　{total.Count:N0}件").Bold();
            TotalCells(table, total, ReportParts.GrandTotalCell);
        });

        ReportParts.PageNumberFooter(page);
    }

    /// <summary>明細の行を描く。</summary>
    /// <param name="table">表。</param>
    /// <param name="line">明細。</param>
    private static void DetailRow(TableDescriptor table, SalesDetailLine line)
    {
        table.Cell().Element(ReportParts.BodyCell).Text($"{line.Date:yyyy/MM/dd}");
        table.Cell().Element(ReportParts.BodyCell).Text(line.SlipNumber);
        table.Cell().Element(ReportParts.BodyCell).Text($"{line.LineNo}");
        table.Cell().Element(ReportParts.BodyCell).Text(line.Customer);
        table.Cell().Element(ReportParts.BodyCell).Text(line.Product);
        table.Cell().Element(ReportParts.BodyCell).Text(line.Category);
        table.Cell().Element(ReportParts.BodyCell).AlignRight().Text(line.Quantity is { } quantity ? $"{quantity:#,##0.########}" : string.Empty);
        table.Cell().Element(ReportParts.BodyCell).Text(line.Unit);
        table.Cell().Element(ReportParts.BodyCell).AlignRight().Text(line.UnitPrice is { } unitPrice ? $"{unitPrice:#,##0.###}" : string.Empty);
        table.Cell().Element(ReportParts.BodyCell).AlignRight().Text($"{line.Amount:N0}");
        table.Cell().Element(ReportParts.BodyCell).Text(line.TaxCategory);
        table.Cell().Element(ReportParts.BodyCell).Text(line.Note);
    }

    /// <summary>小計の行を描く。内側の小計は細い罫線、外側（得意先別・商品別の得意先の小計）は濃い罫線にする。</summary>
    /// <param name="table">表。</param>
    /// <param name="entry">小計の行。</param>
    private static void SubtotalRow(TableDescriptor table, SalesDetailEntry entry)
    {
        Func<IContainer, IContainer> style = entry.Level >= 2 ? ReportParts.TotalCell : ReportParts.SubtotalCell;
        var totals = entry.Totals!;
        table.Cell().ColumnSpan(LabelColumns).Element(style).Text($"{entry.Label}　{totals.Count:N0}件").Bold();
        TotalCells(table, totals, style);
    }

    /// <summary>小計・合計の、数量から備考までの列を描く。</summary>
    /// <param name="table">表。</param>
    /// <param name="totals">小計・合計。</param>
    /// <param name="style">マスの装飾。</param>
    private static void TotalCells(TableDescriptor table, SalesDetailTotals totals, Func<IContainer, IContainer> style)
    {
        table.Cell().Element(style).AlignRight().Text(totals.Quantity is { } q ? $"{q:#,##0.########}" : string.Empty).Bold();
        table.Cell().Element(style).Text(totals.QuantityUnit).Bold();
        table.Cell().Element(style).Text(string.Empty);
        table.Cell().Element(style).AlignRight().Text($"{totals.Amount:N0}").Bold();
        table.Cell().ColumnSpan(ColumnCount - LabelColumns - 4).Element(style).Text(string.Empty);
    }
}
