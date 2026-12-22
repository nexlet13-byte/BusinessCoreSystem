using BusinessCore.Application.Reports;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace BusinessCore.Infrastructure.Reports;

/// <summary>入金明細一覧の PDF（A4横）。</summary>
public sealed class ReceiptDetailListRenderer : IReceiptDetailListRenderer
{
    /// <summary>小計・合計の見出しが占める列の数（金額の列の手前まで）。</summary>
    private const uint LabelColumns = 5;

    /// <inheritdoc/>
    public byte[] Render(ReceiptDetailListModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        ReportParts.Initialize();
        return Document.Create(document => document.Page(page => Compose(page, model))).GeneratePdf();
    }

    /// <summary>ページの内容を組み立てる。</summary>
    /// <param name="page">ページ。</param>
    /// <param name="model">一覧の内容。</param>
    private static void Compose(PageDescriptor page, ReceiptDetailListModel model)
    {
        page.Size(PageSizes.A4.Landscape());
        page.Margin(24);
        page.DefaultTextStyle(style => style.FontFamily(ReportParts.FontName).FontSize(8));

        page.Header().PaddingBottom(6).Column(column =>
        {
            column.Item().Row(row =>
            {
                row.RelativeItem().Text($"入金明細一覧（{ReceiptDetailListModel.SortName(model.Sort)}）").FontSize(14).Bold();
                row.ConstantItem(220).AlignRight().AlignBottom()
                    .Text($"入金日 {model.From:yyyy年M月d日}〜{model.To:yyyy年M月d日}").FontSize(9);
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
                columns.RelativeColumn(1.2f); // 入金日
                columns.RelativeColumn(1.5f); // 入金番号
                columns.RelativeColumn(0.5f); // 行
                columns.RelativeColumn(2.8f); // 請求先
                columns.RelativeColumn(1.6f); // 区分
                columns.RelativeColumn(1.4f); // 金額
                columns.RelativeColumn(2.6f); // 銀行口座
                columns.RelativeColumn(1.4f); // 請求書番号
                columns.RelativeColumn(2.2f); // 備考
            });

            // 見出しは、各ページの先頭に繰り返す。
            table.Header(header =>
            {
                string[] left = ["入金日", "入金番号", "行", "請求先", "区分"];
                foreach (var heading in left)
                {
                    header.Cell().Element(ReportParts.HeadingCell).Text(heading);
                }

                header.Cell().Element(ReportParts.HeadingCell).AlignRight().Text("金額");
                header.Cell().Element(ReportParts.HeadingCell).Text("銀行口座");
                header.Cell().Element(ReportParts.HeadingCell).Text("請求書番号");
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
                    Totals(table, $"{entry.Label}　{entry.Totals!.Count:N0}件", entry.Totals, ReportParts.SubtotalCell);
                }
            }

            Totals(table, model.IsEmpty ? "該当なし" : $"合計　{model.Total.Count:N0}件", model.Total, ReportParts.GrandTotalCell);
        });

        ReportParts.PageNumberFooter(page);
    }

    /// <summary>明細の行を描く。マイナス（赤伝）の金額は赤字にする。</summary>
    /// <param name="table">表。</param>
    /// <param name="line">明細。</param>
    private static void DetailRow(TableDescriptor table, ReceiptDetailLine line)
    {
        table.Cell().Element(ReportParts.BodyCell).Text($"{line.Date:yyyy/MM/dd}");
        table.Cell().Element(ReportParts.BodyCell).Text(line.ReceiptNumber);
        table.Cell().Element(ReportParts.BodyCell).Text($"{line.LineNo}");
        table.Cell().Element(ReportParts.BodyCell).Text(line.Customer);
        table.Cell().Element(ReportParts.BodyCell).Text(line.Category);
        var amount = table.Cell().Element(ReportParts.BodyCell).AlignRight().Text($"{line.Amount:N0}");
        if (line.Amount < 0)
        {
            amount.FontColor(Colors.Red.Medium);
        }

        table.Cell().Element(ReportParts.BodyCell).Text(line.BankAccount);
        table.Cell().Element(ReportParts.BodyCell).Text(line.InvoiceNumber);
        table.Cell().Element(ReportParts.BodyCell).Text(line.Note);
    }

    /// <summary>小計・合計の行を描く。</summary>
    /// <param name="table">表。</param>
    /// <param name="label">見出し。</param>
    /// <param name="totals">小計・合計。</param>
    /// <param name="style">マスの装飾。</param>
    private static void Totals(TableDescriptor table, string label, ReceiptDetailTotals totals, Func<IContainer, IContainer> style)
    {
        table.Cell().ColumnSpan(LabelColumns).Element(style).Text(label).Bold();
        var amount = table.Cell().Element(style).AlignRight().Text($"{totals.Amount:N0}").Bold();
        if (totals.Amount < 0)
        {
            amount.FontColor(Colors.Red.Medium);
        }

        table.Cell().ColumnSpan(3).Element(style).Text(string.Empty);
    }
}
