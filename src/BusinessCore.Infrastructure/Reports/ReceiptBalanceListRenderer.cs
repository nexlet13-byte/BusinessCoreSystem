using BusinessCore.Application.Reports;
using QuestPDF.Fluent;
using QuestPDF.Helpers;

namespace BusinessCore.Infrastructure.Reports;

/// <summary>入金残一覧の PDF（A4横）。</summary>
public sealed class ReceiptBalanceListRenderer : IReceiptBalanceListRenderer
{
    /// <summary>金額の列の数（今回請求額、請求後の入金額、入金残）。</summary>
    private const int AmountColumns = 3;

    /// <inheritdoc/>
    public byte[] Render(ReceiptBalanceListModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        ReportParts.Initialize();
        return Document.Create(document => document.Page(page => Compose(page, model))).GeneratePdf();
    }

    /// <summary>ページの内容を組み立てる。</summary>
    /// <param name="page">ページ。</param>
    /// <param name="model">一覧の内容。</param>
    private static void Compose(PageDescriptor page, ReceiptBalanceListModel model)
    {
        page.Size(PageSizes.A4.Landscape());
        page.Margin(20);
        page.DefaultTextStyle(style => style.FontFamily(ReportParts.FontName).FontSize(8));

        page.Header().PaddingBottom(6).Column(column =>
        {
            column.Item().Row(row =>
            {
                row.RelativeItem().Text("入金残一覧（請求書ごと）").FontSize(14).Bold();
                row.ConstantItem(200).AlignRight().AlignBottom().Text($"基準日 {model.AsOf:yyyy年M月d日}").FontSize(10);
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
                columns.RelativeColumn(3.5f);
                columns.RelativeColumn(1.6f);
                columns.RelativeColumn(1.4f);
                columns.RelativeColumn(1.4f);
                for (var i = 0; i < AmountColumns; i++)
                {
                    columns.RelativeColumn(1.6f);
                }

                columns.RelativeColumn(1.2f);
            });

            // 見出しは、各ページの先頭に繰り返す。
            table.Header(header =>
            {
                header.Cell().Element(ReportParts.HeadingCell).Text("請求先");
                header.Cell().Element(ReportParts.HeadingCell).Text("請求書番号");
                header.Cell().Element(ReportParts.HeadingCell).Text("締日");
                header.Cell().Element(ReportParts.HeadingCell).Text("入金予定日");
                header.Cell().Element(ReportParts.HeadingCell).AlignRight().Text("今回請求額");
                header.Cell().Element(ReportParts.HeadingCell).AlignRight().Text("請求後の入金");
                header.Cell().Element(ReportParts.HeadingCell).AlignRight().Text("入金残");
                header.Cell().Element(ReportParts.HeadingCell).AlignRight().Text("超過日数");
            });

            foreach (var group in model.Groups)
            {
                if (group.Label is not null)
                {
                    table.Cell().ColumnSpan(8).Element(ReportParts.BodyCell).Text($"担当者：{group.Label}").Bold();
                }

                foreach (var row in group.Rows)
                {
                    table.Cell().Element(ReportParts.BodyCell).Text($"{row.CustomerCode} {row.CustomerName}");
                    table.Cell().Element(ReportParts.BodyCell).Text(row.IsOpening ? "開始残高" : row.InvoiceNumber);
                    table.Cell().Element(ReportParts.BodyCell).Text($"{row.ClosingDate:yyyy/MM/dd}");
                    table.Cell().Element(ReportParts.BodyCell).Text(row.DueDate is { } due ? $"{due:yyyy/MM/dd}" : string.Empty);
                    table.Cell().Element(ReportParts.BodyCell).AlignRight().Text($"{row.Billed:N0}");
                    table.Cell().Element(ReportParts.BodyCell).AlignRight().Text($"{row.Received:N0}");
                    table.Cell().Element(ReportParts.BodyCell).AlignRight().Text($"{row.Remaining:N0}");
                    var overdue = table.Cell().Element(ReportParts.BodyCell).AlignRight().Text(row.OverdueDays > 0 ? $"{row.OverdueDays}日" : string.Empty);
                    if (row.OverdueDays > 0)
                    {
                        overdue.FontColor(Colors.Red.Medium);
                    }
                }

                if (group.Label is not null)
                {
                    Total(table, "小計", group.Subtotal);
                }
            }

            Total(table, model.IsEmpty ? "該当なし" : "合計", model.Total);
        });

        ReportParts.PageNumberFooter(page);
    }

    /// <summary>小計・合計の行を描く。</summary>
    /// <param name="table">表。</param>
    /// <param name="label">見出し。</param>
    /// <param name="amounts">金額。</param>
    private static void Total(TableDescriptor table, string label, ReceiptBalanceAmounts amounts)
    {
        table.Cell().ColumnSpan(4).Element(ReportParts.TotalCell).Text(label).Bold();
        table.Cell().Element(ReportParts.TotalCell).AlignRight().Text($"{amounts.Billed:N0}").Bold();
        table.Cell().Element(ReportParts.TotalCell).AlignRight().Text($"{amounts.Received:N0}").Bold();
        table.Cell().Element(ReportParts.TotalCell).AlignRight().Text($"{amounts.Remaining:N0}").Bold();
        table.Cell().Element(ReportParts.TotalCell).Text(string.Empty);
    }
}
