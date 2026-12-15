using BusinessCore.Application.Reports;
using BusinessCore.Domain.Billing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace BusinessCore.Infrastructure.Reports;

/// <summary>売掛金年齢表の PDF（A4縦）。</summary>
public sealed class ReceivableAgingRenderer : IReceivableAgingRenderer
{
    /// <summary>金額の列の見出し。</summary>
    private static readonly string[] Headings = ["当月", "1か月前", "2か月前", "3か月以上前", "合計"];

    /// <inheritdoc/>
    public byte[] Render(ReceivableAgingModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        ReportParts.Initialize();
        return Document.Create(document => document.Page(page => Compose(page, model))).GeneratePdf();
    }

    /// <summary>ページの内容を組み立てる。</summary>
    /// <param name="page">ページ。</param>
    /// <param name="model">年齢表の内容。</param>
    private static void Compose(PageDescriptor page, ReceivableAgingModel model)
    {
        page.Size(PageSizes.A4);
        page.Margin(20);
        page.DefaultTextStyle(style => style.FontFamily(ReportParts.FontName).FontSize(8));

        page.Header().PaddingBottom(6).Column(column =>
        {
            column.Item().Row(row =>
            {
                row.RelativeItem().Text("売掛金年齢表").FontSize(14).Bold();
                row.ConstantItem(200).AlignRight().AlignBottom().Text($"{model.Month:yyyy年M月}末").FontSize(10);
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
                columns.RelativeColumn(3f);
                foreach (var _ in Headings)
                {
                    columns.RelativeColumn();
                }
            });

            // 見出しは、各ページの先頭に繰り返す。
            table.Header(header =>
            {
                header.Cell().Element(HeadingCell).Text("請求先");
                foreach (var heading in Headings)
                {
                    header.Cell().Element(HeadingCell).AlignRight().Text(heading);
                }
            });

            foreach (var group in model.Groups)
            {
                if (group.Label is not null)
                {
                    table.Cell().ColumnSpan((uint)Headings.Length + 1).Element(BodyCell).Text($"担当者：{group.Label}").Bold();
                }

                foreach (var row in group.Rows)
                {
                    table.Cell().Element(BodyCell).Text($"{row.CustomerCode} {row.CustomerName}");
                    Amounts(table, row.Amounts, bold: false);
                }

                if (group.Label is not null)
                {
                    table.Cell().Element(TotalCell).Text("小計").Bold();
                    Amounts(table, group.Subtotal, bold: true);
                }
            }

            table.Cell().Element(TotalCell).Text(model.IsEmpty ? "該当なし" : "合計").Bold();
            Amounts(table, model.Total, bold: true);
        });

        page.Footer().AlignCenter().Text(text =>
        {
            text.CurrentPageNumber();
            text.Span(" / ");
            text.TotalPages();
        });
    }

    /// <summary>金額の列を1行分描く。</summary>
    /// <param name="table">表。</param>
    /// <param name="a">金額。</param>
    /// <param name="bold">太字にするか（小計・合計）。</param>
    private static void Amounts(TableDescriptor table, AgingBuckets a, bool bold)
    {
        decimal[] values = [a.Current, a.OneMonth, a.TwoMonths, a.ThreeMonthsOrMore, a.Total];
        for (var i = 0; i < values.Length; i++)
        {
            // 内訳の列は、0を空欄にして、残っている月が目に付くようにする（合計は常に出す）。
            var blank = i < values.Length - 1 && values[i] == 0;
            var text = table.Cell().Element(bold ? TotalCell : BodyCell).AlignRight().Text(blank ? "" : $"{values[i]:N0}");
            if (bold)
            {
                text.Bold();
            }
        }
    }

    /// <summary>見出しのマス。</summary>
    /// <param name="cell">マス。</param>
    /// <returns>装飾したマス。</returns>
    private static IContainer HeadingCell(IContainer cell)
        => cell.BorderBottom(0.8f).Background(Colors.Grey.Lighten3).PaddingVertical(3).PaddingHorizontal(2).AlignBottom();

    /// <summary>明細のマス。</summary>
    /// <param name="cell">マス。</param>
    /// <returns>装飾したマス。</returns>
    private static IContainer BodyCell(IContainer cell)
        => cell.BorderBottom(0.25f).BorderColor(Colors.Grey.Lighten1).PaddingVertical(3).PaddingHorizontal(2);

    /// <summary>小計・合計のマス。</summary>
    /// <param name="cell">マス。</param>
    /// <returns>装飾したマス。</returns>
    private static IContainer TotalCell(IContainer cell)
        => cell.BorderBottom(0.8f).Background(Colors.Grey.Lighten4).PaddingVertical(3).PaddingHorizontal(2);
}
