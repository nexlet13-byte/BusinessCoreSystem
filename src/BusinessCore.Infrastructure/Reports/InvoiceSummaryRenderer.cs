using BusinessCore.Application.Reports;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace BusinessCore.Infrastructure.Reports;

/// <summary>請求一覧表の PDF（A4横）。</summary>
public sealed class InvoiceSummaryRenderer : IInvoiceSummaryRenderer
{
    /// <inheritdoc/>
    public byte[] Render(InvoiceSummaryModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        ReportParts.Initialize();
        return Document.Create(document => document.Page(page => Compose(page, model))).GeneratePdf();
    }

    /// <summary>ページの内容を組み立てる。</summary>
    /// <param name="page">ページ。</param>
    /// <param name="model">一覧表の内容。</param>
    private static void Compose(PageDescriptor page, InvoiceSummaryModel model)
    {
        page.Size(PageSizes.A4.Landscape());
        page.Margin(24);
        page.DefaultTextStyle(style => style.FontFamily(ReportParts.FontName).FontSize(8));

        page.Header().PaddingBottom(6).Column(column =>
        {
            column.Item().Row(row =>
            {
                row.RelativeItem().Text("請求一覧表").FontSize(14).Bold();
                row.ConstantItem(260).AlignRight().AlignBottom()
                    .Text($"締日 {model.From:yyyy年M月d日}〜{model.To:yyyy年M月d日}").FontSize(10);
            });
            if (model.Conditions.Length > 0)
            {
                column.Item().Text(model.Conditions);
            }
        });

        string[] headings = model.ShowsCarryOver
            ? ["前回請求額", "入金額", "繰越額", "売上（税抜）", "消費税", "今回請求額"]
            : ["売上（税抜）", "消費税", "売上（税込）"];

        page.Content().Column(content =>
        {
            content.Item().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn(2.6f);
                    columns.RelativeColumn(0.9f);
                    columns.RelativeColumn(1.1f);
                    foreach (var _ in headings)
                    {
                        columns.RelativeColumn();
                    }

                    columns.RelativeColumn(0.9f);
                });

                // 見出しは、各ページの先頭に繰り返す。
                table.Header(header =>
                {
                    header.Cell().Element(ReportParts.HeadingCell).Text("請求先");
                    header.Cell().Element(ReportParts.HeadingCell).Text("締日");
                    header.Cell().Element(ReportParts.HeadingCell).Text("請求番号");
                    foreach (var heading in headings)
                    {
                        header.Cell().Element(ReportParts.HeadingCell).AlignRight().Text(heading);
                    }

                    header.Cell().Element(ReportParts.HeadingCell).AlignRight().Text("入金予定日");
                });

                foreach (var group in model.Groups)
                {
                    if (group.Label is not null)
                    {
                        table.Cell().ColumnSpan((uint)headings.Length + 4).Element(ReportParts.BodyCell).Text($"担当者：{group.Label}").Bold();
                    }

                    foreach (var row in group.Rows)
                    {
                        Row(table, row, model.ShowsCarryOver);
                    }

                    if (group.Label is not null)
                    {
                        Total(table, "小計", group.Subtotal, model.ShowsCarryOver);
                    }
                }

                Total(table, model.IsEmpty ? "該当なし" : "合計", model.Total, model.ShowsCarryOver);
            });

            if (model.HasMigration)
            {
                content.Item().PaddingTop(4).Text("※ 開始残高の移行前の売上（税込）を含みます。");
            }
        });

        ReportParts.PageNumberFooter(page);
    }

    /// <summary>請求書を1行描く。</summary>
    /// <param name="table">表。</param>
    /// <param name="row">行。</param>
    /// <param name="carry">繰越に関わる列を出すか。</param>
    private static void Row(TableDescriptor table, InvoiceSummaryRow row, bool carry)
    {
        table.Cell().Element(ReportParts.BodyCell).Text($"{row.CustomerCode} {row.CustomerName}");
        table.Cell().Element(ReportParts.BodyCell).Text($"{row.ClosingDate:yyyy/MM/dd}");
        table.Cell().Element(ReportParts.BodyCell).Text(row.InvoiceNumber);
        foreach (var value in carry ? new[] { row.Previous, row.Receipts, row.CarriedOver } : [])
        {
            table.Cell().Element(ReportParts.BodyCell).AlignRight().Text($"{value:N0}");
        }

        table.Cell().Element(ReportParts.BodyCell).AlignRight().Text($"{(row.MigrationSales != 0 ? "※" : "")}{row.Sales:N0}");
        table.Cell().Element(ReportParts.BodyCell).AlignRight().Text($"{row.Tax:N0}");
        table.Cell().Element(ReportParts.BodyCell).AlignRight().Text($"{(carry ? row.Billed : row.SalesWithTax):N0}");
        table.Cell().Element(ReportParts.BodyCell).AlignRight().Text($"{row.DueDate:yyyy/MM/dd}");
    }

    /// <summary>小計・合計を1行描く。</summary>
    /// <param name="table">表。</param>
    /// <param name="label">行の見出し。</param>
    /// <param name="a">金額。</param>
    /// <param name="carry">繰越に関わる列を出すか。</param>
    private static void Total(TableDescriptor table, string label, InvoiceSummaryAmounts a, bool carry)
    {
        table.Cell().ColumnSpan(3).Element(ReportParts.TotalCell).Text(label).Bold();
        foreach (var value in carry
            ? new[] { a.Previous, a.Receipts, a.CarriedOver, a.Sales, a.Tax, a.Billed }
            : [a.Sales, a.Tax, a.SalesWithTax])
        {
            table.Cell().Element(ReportParts.TotalCell).AlignRight().Text($"{value:N0}").Bold();
        }

        table.Cell().Element(ReportParts.TotalCell);
    }
}
