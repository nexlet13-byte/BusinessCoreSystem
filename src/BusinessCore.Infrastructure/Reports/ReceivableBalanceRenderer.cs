using BusinessCore.Application.Reports;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace BusinessCore.Infrastructure.Reports;

/// <summary>売掛金残高一覧表の PDF（A4横）。</summary>
public sealed class ReceivableBalanceRenderer : IReceivableBalanceRenderer
{
    /// <summary>金額の列の見出し。</summary>
    private static readonly string[] Headings =
    [
        "前月末残高", "当月売上\n（税抜）", "消費税", "現金・振込", "手形・電債", "相殺", "手数料", "値引・割引", "その他",
        "入金計", "当月末残高", "未請求の売上",
    ];

    /// <inheritdoc/>
    public byte[] Render(ReceivableBalanceModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        ReportParts.Initialize();
        return Document.Create(document => document.Page(page => Compose(page, model))).GeneratePdf();
    }

    /// <summary>ページの内容を組み立てる。</summary>
    /// <param name="page">ページ。</param>
    /// <param name="model">一覧表の内容。</param>
    private static void Compose(PageDescriptor page, ReceivableBalanceModel model)
    {
        page.Size(PageSizes.A4.Landscape());
        page.Margin(20);
        page.DefaultTextStyle(style => style.FontFamily(ReportParts.FontName).FontSize(7));

        page.Header().PaddingBottom(6).Column(column =>
        {
            column.Item().Row(row =>
            {
                row.RelativeItem().Text("売掛金残高一覧表").FontSize(14).Bold();
                row.ConstantItem(200).AlignRight().AlignBottom().Text($"{model.Month:yyyy年M月}分").FontSize(10);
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
                columns.RelativeColumn(2.4f);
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
    private static void Amounts(TableDescriptor table, ReceivableAmounts a, bool bold)
    {
        decimal[] values =
        [
            a.Previous, a.Sales, a.Tax, a.CashReceipts, a.NoteReceipts, a.OffsetReceipts, a.FeeReceipts,
            a.DiscountReceipts, a.OtherReceipts, a.ReceiptTotal, a.Balance, a.Unbilled,
        ];
        for (var i = 0; i < values.Length; i++)
        {
            // 入金の内訳（4〜9列目）は、0を空欄にして、使った区分が目に付くようにする。
            var blank = i is >= 3 and <= 8 && values[i] == 0;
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
