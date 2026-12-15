using BusinessCore.Application.Reports;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace BusinessCore.Infrastructure.Reports;

/// <summary>得意先元帳の PDF（A4横、1社ごとに改ページ）。</summary>
public sealed class CustomerLedgerRenderer : ICustomerLedgerRenderer
{
    /// <summary>残高を出す元帳の、単価より右の見出し。</summary>
    private static readonly string[] BalanceHeadings = ["単価", "売上", "入金", "残高"];

    /// <summary>売上の明細だけの元帳の、単価より右の見出し。</summary>
    private static readonly string[] SalesHeadings = ["単価", "売上"];

    /// <inheritdoc/>
    public byte[] Render(CustomerLedgerModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        ReportParts.Initialize();
        return Document.Create(document =>
        {
            if (model.Sheets.Count == 0)
            {
                document.Page(page => Compose(page, model, null));
            }

            foreach (var sheet in model.Sheets)
            {
                document.Page(page => Compose(page, model, sheet));
            }
        }).GeneratePdf();
    }

    /// <summary>1社分のページを組み立てる。</summary>
    /// <param name="page">ページ。</param>
    /// <param name="model">元帳の内容。</param>
    /// <param name="sheet">1社分の元帳。対象がなければ null。</param>
    private static void Compose(PageDescriptor page, CustomerLedgerModel model, CustomerLedgerSheet? sheet)
    {
        page.Size(PageSizes.A4.Landscape());
        page.Margin(24);
        page.DefaultTextStyle(style => style.FontFamily(ReportParts.FontName).FontSize(8));

        page.Header().PaddingBottom(6).Column(column =>
        {
            column.Item().Row(row =>
            {
                row.RelativeItem().Text("得意先元帳").FontSize(14).Bold();
                row.ConstantItem(260).AlignRight().AlignBottom()
                    .Text($"{model.From:yyyy年M月d日}〜{model.To:yyyy年M月d日}").FontSize(10);
            });
            if (sheet is not null)
            {
                column.Item().Row(row =>
                {
                    row.RelativeItem().Text($"{sheet.CustomerCode} {sheet.CustomerName}").FontSize(11).Bold();
                    if (sheet.StaffName is not null)
                    {
                        row.ConstantItem(200).AlignRight().Text($"担当者：{sheet.StaffName}");
                    }
                });
            }

            if (model.Conditions.Length > 0)
            {
                column.Item().Text(model.Conditions);
            }
        });

        page.Content().Column(content =>
        {
            if (sheet is null)
            {
                content.Item().Text("この条件の元帳はありません。");
                return;
            }

            content.Item().Table(table => Rows(table, model.ByBillingCustomer, sheet));
            content.Item().PaddingTop(4).Text(model.ByBillingCustomer
                ? "※は軽減税率の商品です。"
                : "※は軽減税率の商品です。請求の締めで生じる消費税の調整は含みません。");
        });

        page.Footer().AlignCenter().Text(text =>
        {
            text.CurrentPageNumber();
            text.Span(" / ");
            text.TotalPages();
        });
    }

    /// <summary>元帳の表を描く。</summary>
    /// <param name="table">表。</param>
    /// <param name="balances">残高と入金の列を出すか。</param>
    /// <param name="sheet">1社分の元帳。</param>
    private static void Rows(TableDescriptor table, bool balances, CustomerLedgerSheet sheet)
    {
        table.ColumnsDefinition(columns =>
        {
            columns.ConstantColumn(56);
            columns.ConstantColumn(56);
            columns.RelativeColumn();
            columns.ConstantColumn(50);
            columns.ConstantColumn(30);
            columns.ConstantColumn(60);
            columns.ConstantColumn(66);
            if (balances)
            {
                columns.ConstantColumn(66);
                columns.ConstantColumn(70);
            }
        });

        // 見出しは、各ページの先頭に繰り返す。
        table.Header(header =>
        {
            header.Cell().Element(HeadingCell).Text("日付");
            header.Cell().Element(HeadingCell).Text("伝票番号");
            header.Cell().Element(HeadingCell).Text("摘要");
            header.Cell().Element(HeadingCell).AlignRight().Text("数量");
            header.Cell().Element(HeadingCell).Text("単位");
            foreach (var title in balances ? BalanceHeadings : SalesHeadings)
            {
                header.Cell().Element(HeadingCell).AlignRight().Text(title);
            }
        });

        foreach (var row in sheet.Rows)
        {
            table.Cell().Element(BodyCell).Text($"{row.Date:yyyy/MM/dd}");
            table.Cell().Element(BodyCell).Text(row.Number);
            table.Cell().Element(BodyCell).Text(row.Description);
            table.Cell().Element(BodyCell).AlignRight().Text($"{row.Quantity:#,##0.#####}");
            table.Cell().Element(BodyCell).Text(row.Unit);
            table.Cell().Element(BodyCell).AlignRight().Text($"{row.UnitPrice:#,##0.##}");
            table.Cell().Element(BodyCell).AlignRight().Text($"{row.Sales:N0}");
            if (balances)
            {
                table.Cell().Element(BodyCell).AlignRight().Text($"{row.Receipt:N0}");
                table.Cell().Element(BodyCell).AlignRight().Text($"{row.Balance:N0}");
            }
        }

        // 合計（税抜の売上、消費税、入金、期末残高）。
        Total(table, balances, "売上（税抜）合計", sheet.SalesTotal, null, null);
        Total(table, balances, "消費税合計", sheet.TaxTotal, null, null);
        Total(table, balances, "合計", sheet.SalesTotal + sheet.TaxTotal, sheet.ReceiptTotal, sheet.EndBalance);
    }

    /// <summary>合計を1行描く。</summary>
    /// <param name="table">表。</param>
    /// <param name="balances">残高と入金の列を出すか。</param>
    /// <param name="label">行の見出し。</param>
    /// <param name="sales">売上の欄の金額。</param>
    /// <param name="receipts">入金の欄の金額。</param>
    /// <param name="balance">残高の欄の金額。</param>
    private static void Total(TableDescriptor table, bool balances, string label, decimal sales, decimal? receipts, decimal? balance)
    {
        table.Cell().ColumnSpan(6).Element(TotalCell).AlignRight().Text(label).Bold();
        table.Cell().Element(TotalCell).AlignRight().Text($"{sales:N0}").Bold();
        if (balances)
        {
            table.Cell().Element(TotalCell).AlignRight().Text($"{receipts:N0}").Bold();
            table.Cell().Element(TotalCell).AlignRight().Text($"{balance:N0}").Bold();
        }
    }

    /// <summary>見出しのマス。</summary>
    /// <param name="cell">マス。</param>
    /// <returns>装飾したマス。</returns>
    private static IContainer HeadingCell(IContainer cell)
        => cell.BorderBottom(0.8f).Background(Colors.Grey.Lighten3).PaddingVertical(3).PaddingHorizontal(2);

    /// <summary>明細のマス。</summary>
    /// <param name="cell">マス。</param>
    /// <returns>装飾したマス。</returns>
    private static IContainer BodyCell(IContainer cell)
        => cell.BorderBottom(0.25f).BorderColor(Colors.Grey.Lighten1).PaddingVertical(2).PaddingHorizontal(2);

    /// <summary>合計のマス。</summary>
    /// <param name="cell">マス。</param>
    /// <returns>装飾したマス。</returns>
    private static IContainer TotalCell(IContainer cell)
        => cell.BorderBottom(0.8f).Background(Colors.Grey.Lighten4).PaddingVertical(2).PaddingHorizontal(2);
}
