using BusinessCore.Application.Reports;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace BusinessCore.Infrastructure.Reports;

/// <summary>売上集計の PDF（A4縦）。</summary>
public sealed class SalesSummaryRenderer : ISalesSummaryRenderer
{
    /// <inheritdoc/>
    public byte[] Render(SalesSummaryModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        ReportParts.Initialize();
        return Document.Create(document => document.Page(page => Compose(page, model))).GeneratePdf();
    }

    /// <summary>ページの内容を組み立てる。</summary>
    /// <param name="page">ページ。</param>
    /// <param name="model">集計の内容。</param>
    private static void Compose(PageDescriptor page, SalesSummaryModel model)
    {
        page.Size(PageSizes.A4);
        page.Margin(24);
        page.DefaultTextStyle(style => style.FontFamily(ReportParts.FontName).FontSize(8));

        page.Header().PaddingBottom(6).Column(column =>
        {
            column.Item().Row(row =>
            {
                row.RelativeItem().Text($"売上集計（{model.Title}）").FontSize(14).Bold();
                row.ConstantItem(200).AlignRight().AlignBottom()
                    .Text($"売上日 {model.From:yyyy年M月d日}〜{model.To:yyyy年M月d日}").FontSize(9);
            });
            if (model.Conditions.Length > 0)
            {
                column.Item().Text(model.Conditions);
            }
        });

        var labels = model.Second is null ? 1 : 2;
        page.Content().Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                for (var i = 0; i < labels; i++)
                {
                    columns.RelativeColumn(3);
                }

                foreach (var _ in Headings(model))
                {
                    columns.RelativeColumn();
                }
            });

            // 見出しは、各ページの先頭に繰り返す。
            table.Header(header =>
            {
                header.Cell().Element(HeadingCell).Text(SalesSummaryModel.AxisName(model.First));
                if (model.Second is { } second)
                {
                    header.Cell().Element(HeadingCell).Text(SalesSummaryModel.AxisName(second));
                }

                foreach (var heading in Headings(model))
                {
                    header.Cell().Element(HeadingCell).AlignRight().Text(heading);
                }
            });

            foreach (var group in model.Groups)
            {
                if (model.Second is null)
                {
                    table.Cell().Element(BodyCell).Text(group.Label);
                    Amounts(table, group.Amounts, model, BodyCell, bold: false);
                    continue;
                }

                foreach (var row in group.Rows)
                {
                    table.Cell().Element(BodyCell).Text(group.Label);
                    table.Cell().Element(BodyCell).Text(row.Label);
                    Amounts(table, row.Amounts, model, BodyCell, bold: false);
                }

                table.Cell().ColumnSpan(2).Element(SubtotalCell).Text($"{group.Label}　小計").Bold();
                Amounts(table, group.Amounts, model, SubtotalCell, bold: true);
            }

            table.Cell().ColumnSpan((uint)labels).Element(TotalCell).Text(model.IsEmpty ? "該当なし" : "合計").Bold();
            Amounts(table, model.Total, model, TotalCell, bold: true);
        });

        page.Footer().AlignCenter().Text(text =>
        {
            text.CurrentPageNumber();
            text.Span(" / ");
            text.TotalPages();
        });
    }

    /// <summary>金額の列の見出し。</summary>
    /// <param name="model">集計の内容。</param>
    /// <returns>見出し。</returns>
    private static string[] Headings(SalesSummaryModel model) =>
    [
        "伝票数",
        .. model.ShowsQuantity ? (string[])["数量"] : [],
        "売上（税抜）",
        .. model.ShowsTax ? (string[])["消費税", "売上（税込）"] : [],
    ];

    /// <summary>金額の列を描く。</summary>
    /// <param name="table">表。</param>
    /// <param name="a">金額。</param>
    /// <param name="model">集計の内容。</param>
    /// <param name="style">マスの装飾。</param>
    /// <param name="bold">太字にするか。</param>
    private static void Amounts(
        TableDescriptor table, SalesSummaryAmounts a, SalesSummaryModel model, Func<IContainer, IContainer> style, bool bold)
    {
        string[] values =
        [
            $"{a.Count:N0}",
            .. model.ShowsQuantity ? (string[])[a.Quantity is { } q ? $"{q:#,##0.########}" : "－"] : [],
            $"{a.Amount:N0}",
            .. model.ShowsTax ? (string[])[$"{a.Tax:N0}", $"{a.AmountWithTax:N0}"] : [],
        ];
        foreach (var value in values)
        {
            var text = table.Cell().Element(style).AlignRight().Text(value);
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

    /// <summary>小計のマス。</summary>
    /// <param name="cell">マス。</param>
    /// <returns>装飾したマス。</returns>
    private static IContainer SubtotalCell(IContainer cell)
        => cell.BorderBottom(0.5f).Background(Colors.Grey.Lighten4).PaddingVertical(3).PaddingHorizontal(2);

    /// <summary>合計のマス。</summary>
    /// <param name="cell">マス。</param>
    /// <returns>装飾したマス。</returns>
    private static IContainer TotalCell(IContainer cell)
        => cell.BorderBottom(0.8f).Background(Colors.Grey.Lighten3).PaddingVertical(3).PaddingHorizontal(2);
}
