using BusinessCore.Application.Reports;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace BusinessCore.Infrastructure.Reports;

/// <summary>受注残一覧の PDF（A4横）。</summary>
public sealed class OrderBacklogRenderer : IOrderBacklogRenderer
{
    /// <summary>小計・合計の見出しが占める列の数（受注日から希望納期まで）。</summary>
    private const uint LabelColumns = 7;

    /// <inheritdoc/>
    public byte[] Render(OrderBacklogModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        ReportParts.Initialize();
        return Document.Create(document => document.Page(page => Compose(page, model))).GeneratePdf();
    }

    /// <summary>ページの内容を組み立てる。</summary>
    /// <param name="page">ページ。</param>
    /// <param name="model">一覧の内容。</param>
    private static void Compose(PageDescriptor page, OrderBacklogModel model)
    {
        page.Size(PageSizes.A4.Landscape());
        page.Margin(24);
        page.DefaultTextStyle(style => style.FontFamily(ReportParts.FontName).FontSize(8));

        page.Header().PaddingBottom(6).Column(column =>
        {
            column.Item().Row(row =>
            {
                row.RelativeItem().Text($"受注残一覧（{OrderBacklogModel.SortName(model.Sort)}）").FontSize(14).Bold();
                row.ConstantItem(220).AlignRight().AlignBottom().Text($"基準日 {model.AsOf:yyyy年M月d日}").FontSize(9);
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
                columns.RelativeColumn(1.1f); // 受注日
                columns.RelativeColumn(1.5f); // 受注番号
                columns.RelativeColumn(0.45f); // 行
                columns.RelativeColumn(2.1f); // 得意先
                columns.RelativeColumn(2.1f); // 商品
                columns.RelativeColumn(0.8f); // 区分
                columns.RelativeColumn(1.1f); // 希望納期
                columns.RelativeColumn(1.5f); // 受注数量
                columns.RelativeColumn(1.4f); // 出荷済
                columns.RelativeColumn(1.6f); // 受注残
                columns.RelativeColumn(1f); // 単価
                columns.RelativeColumn(1.6f); // 受注残金額
                columns.RelativeColumn(1f); // 備考
            });

            // 見出しは、各ページの先頭に繰り返す。
            table.Header(header =>
            {
                string[] left = ["受注日", "受注番号", "行", "得意先", "商品", "区分", "希望納期"];
                foreach (var heading in left)
                {
                    header.Cell().Element(ReportParts.HeadingCell).Text(heading);
                }

                string[] right = ["受注数量", "出荷済", "受注残", "単価", "残金額（税抜。内税は税込）"];
                foreach (var heading in right)
                {
                    header.Cell().Element(ReportParts.HeadingCell).AlignRight().Text(heading);
                }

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

    /// <summary>明細の行を描く。納期超過の行は赤字にする。</summary>
    /// <param name="table">表。</param>
    /// <param name="line">明細。</param>
    private static void DetailRow(TableDescriptor table, OrderBacklogLine line)
    {
        // 文字を書く。納期超過の行は赤字にする。
        void Write(TextDescriptor cell, string value)
        {
            var span = cell.Span(value);
            if (line.IsOverdue)
            {
                span.FontColor(Colors.Red.Darken2);
            }
        }

        void Left(string value) => table.Cell().Element(ReportParts.BodyCell).Text(t => Write(t, value));
        void Right(string value) => table.Cell().Element(ReportParts.BodyCell).AlignRight().Text(t => Write(t, value));

        Left($"{line.OrderDate:yyyy/MM/dd}");
        Left(line.OrderNumber);
        Left($"{line.LineNo}");
        Left(line.Customer);
        Left(line.Product);
        Left(line.Category);
        Left(line.RequestedDate is { } requested ? $"{requested:yyyy/MM/dd}" : string.Empty);
        Right(line.OrderedText);
        Right(line.ShippedText);
        Right(line.RemainingText);
        Right($"{line.UnitPrice:#,##0.###}");
        Right($"{line.RemainingAmount:N0}");
        Left(line.Note);
    }

    /// <summary>小計の行を描く。内側の小計は細い罫線、外側（得意先別・商品別の得意先の小計）は濃い罫線にする。</summary>
    /// <param name="table">表。</param>
    /// <param name="entry">小計の行。</param>
    private static void SubtotalRow(TableDescriptor table, OrderBacklogEntry entry)
    {
        Func<IContainer, IContainer> style = entry.Level >= 2 ? ReportParts.TotalCell : ReportParts.SubtotalCell;
        var totals = entry.Totals!;
        table.Cell().ColumnSpan(LabelColumns).Element(style).Text($"{entry.Label}　{totals.Count:N0}件").Bold();
        TotalCells(table, totals, style);
    }

    /// <summary>小計・合計の、受注数量から備考までの列を描く（数量は受注残の列に、基準単位で出す）。</summary>
    /// <param name="table">表。</param>
    /// <param name="totals">小計・合計。</param>
    /// <param name="style">マスの装飾。</param>
    private static void TotalCells(TableDescriptor table, OrderBacklogTotals totals, Func<IContainer, IContainer> style)
    {
        table.Cell().ColumnSpan(2).Element(style).Text(string.Empty);
        table.Cell().Element(style).AlignRight().Text(totals.Quantity is { } q ? $"{q:#,##0.#####}{totals.QuantityUnit}" : string.Empty).Bold();
        table.Cell().Element(style).Text(string.Empty);
        table.Cell().Element(style).AlignRight().Text($"{totals.Amount:N0}").Bold();
        table.Cell().Element(style).Text(string.Empty);
    }
}
