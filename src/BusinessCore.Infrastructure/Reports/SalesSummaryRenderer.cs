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
            if (model.PreviousPeriod is { } previous)
            {
                column.Item().AlignRight().Text($"前年同期 {previous.From:yyyy年M月d日}〜{previous.To:yyyy年M月d日}").FontSize(9);
            }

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
                    // 比較の列が増えると金額の列が狭くなって見出しが折り返すので、そのときだけ軸の列を狭くする。
                    columns.RelativeColumn(model.Compare ? 1.7f : 3);
                }

                foreach (var heading in Headings(model))
                {
                    // 比較のときは、桁数の少ない伝票数と前年比の列を狭くして、金額の列（符号付きの増減を含む）を広げる。
                    columns.RelativeColumn(model.Compare && heading is "伝票数" or "前年比" ? 0.55f : 1);
                }
            });

            // 見出しは、各ページの先頭に繰り返す。
            table.Header(header =>
            {
                header.Cell().Element(ReportParts.HeadingCell).Text(SalesSummaryModel.AxisName(model.First));
                if (model.Second is { } second)
                {
                    header.Cell().Element(ReportParts.HeadingCell).Text(SalesSummaryModel.AxisName(second));
                }

                foreach (var heading in Headings(model))
                {
                    header.Cell().Element(ReportParts.HeadingCell).AlignRight().Text(heading);
                }
            });

            foreach (var group in model.Groups)
            {
                if (model.Second is null)
                {
                    table.Cell().Element(ReportParts.BodyCell).Text(group.Label);
                    Amounts(table, group.Amounts, group.PreviousAmount, group.Difference, group.Ratio, model, ReportParts.BodyCell, bold: false);
                    continue;
                }

                foreach (var row in group.Rows)
                {
                    table.Cell().Element(ReportParts.BodyCell).Text(group.Label);
                    table.Cell().Element(ReportParts.BodyCell).Text(row.Label);
                    Amounts(table, row.Amounts, row.PreviousAmount, row.Difference, row.Ratio, model, ReportParts.BodyCell, bold: false);
                }

                table.Cell().ColumnSpan(2).Element(ReportParts.SubtotalCell).Text($"{group.Label}　小計").Bold();
                Amounts(table, group.Amounts, group.PreviousAmount, group.Difference, group.Ratio, model, ReportParts.SubtotalCell, bold: true);
            }

            table.Cell().ColumnSpan((uint)labels).Element(ReportParts.GrandTotalCell).Text(model.IsEmpty ? "該当なし" : "合計").Bold();
            Amounts(table, model.Total, model.PreviousAmount, model.Difference, model.Ratio, model, ReportParts.GrandTotalCell, bold: true);
        });

        ReportParts.PageNumberFooter(page);
    }

    /// <summary>金額の列の見出し。</summary>
    /// <param name="model">集計の内容。</param>
    /// <returns>見出し。</returns>
    private static string[] Headings(SalesSummaryModel model) =>
    [
        "伝票数",
        .. model.ShowsQuantity ? (string[])["数量"] : [],
        // 比較の列が増えると金額の列が狭くなるので、そのときだけ短い見出しにする。
        model.Compare ? "税抜売上" : "売上（税抜）",
        .. model.ShowsTax ? (string[])["消費税", model.Compare ? "税込売上" : "売上（税込）"] : [],
        .. model.Compare ? (string[])["前年同期", "増減", "前年比"] : [],
    ];

    /// <summary>金額の列を描く。</summary>
    /// <param name="table">表。</param>
    /// <param name="a">金額。</param>
    /// <param name="previous">前年同期の売上（税抜）。比較しないときは null。</param>
    /// <param name="difference">増減。比較しないときは null。</param>
    /// <param name="ratio">前年比（1.0 が100%）。比べられないときは null。</param>
    /// <param name="model">集計の内容。</param>
    /// <param name="style">マスの装飾。</param>
    /// <param name="bold">太字にするか。</param>
    private static void Amounts(
        TableDescriptor table, SalesSummaryAmounts a, decimal? previous, decimal? difference, decimal? ratio, SalesSummaryModel model, Func<IContainer, IContainer> style, bool bold)
    {
        string[] values =
        [
            $"{a.Count:N0}",
            .. model.ShowsQuantity ? (string[])[a.Quantity is { } q ? $"{q:#,##0.########}" : "－"] : [],
            $"{a.Amount:N0}",
            .. model.ShowsTax ? (string[])[$"{a.Tax:N0}", $"{a.AmountWithTax:N0}"] : [],
            .. model.Compare
                ? (string[])[
                    $"{previous ?? 0m:N0}",
                    SalesSummaryComparison.DifferenceText(difference),
                    SalesSummaryComparison.RatioText(ratio)]
                : [],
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
}
