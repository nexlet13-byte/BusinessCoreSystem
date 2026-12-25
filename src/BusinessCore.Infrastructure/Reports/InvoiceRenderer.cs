using BusinessCore.Application.Reports;
using BusinessCore.Domain.Billing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace BusinessCore.Infrastructure.Reports;

/// <summary>請求書の PDF（A4縦、繰越方式）。</summary>
public sealed class InvoiceRenderer : IInvoiceRenderer
{
    /// <inheritdoc/>
    public byte[] Render(InvoiceModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        ReportParts.Initialize();
        return CreateDocument(model).GeneratePdf();
    }

    /// <inheritdoc/>
    public byte[] Render(IReadOnlyList<InvoiceModel> models)
    {
        ArgumentNullException.ThrowIfNull(models);
        ReportParts.Initialize();
        return Document.Merge(models.Select(CreateDocument)).UseOriginalPageNumbers().GeneratePdf();
    }

    /// <summary>請求書1件分の文書を作る。</summary>
    /// <param name="model">請求書の内容。</param>
    /// <returns>文書。</returns>
    private static Document CreateDocument(InvoiceModel model)
        => Document.Create(document => document.Page(page => Compose(page, model)));

    /// <summary>1ページの内容を組み立てる。</summary>
    /// <param name="page">ページ。</param>
    /// <param name="model">請求書の内容。</param>
    private static void Compose(PageDescriptor page, InvoiceModel model)
    {
        page.Size(PageSizes.A4);
        page.Margin(32);
        page.DefaultTextStyle(style => style.FontFamily(ReportParts.FontName).FontSize(9));

        page.Header().PaddingBottom(8).Row(row =>
        {
            row.RelativeItem().Text("御請求書").FontSize(18).Bold();
            row.ConstantItem(200).Column(column =>
            {
                column.Item().AlignRight().Text($"請求番号　{model.InvoiceNumber}");
                column.Item().AlignRight().Text($"締日　{model.ClosingDate:yyyy年M月d日}");
            });
        });

        page.Content().Column(column =>
        {
            column.Spacing(10);
            column.Item().Row(row =>
            {
                row.RelativeItem().PaddingRight(12).Element(c => Recipient(c, model));
                row.ConstantItem(230).Element(c => ReportParts.Issuer(c, model.Issuer, model.StaffName, model.Seals));
            });
            column.Item().Text("下記のとおりご請求申し上げます。");
            column.Item().Element(c => Balance(c, model));
            column.Item().Row(row =>
            {
                row.RelativeItem().Text($"お支払期限：{model.DueDate:yyyy年M月d日}").Bold();
                if (model.BankAccount is not null)
                {
                    row.RelativeItem(2).AlignRight().Text($"お振込先：{model.BankAccount}");
                }
            });
            column.Item().Element(c => Details(c, model));
            column.Item().ShowEntire().Element(c => Summary(c, model));
        });

        page.Footer().AlignCenter().Text(text =>
        {
            text.DefaultTextStyle(style => style.FontSize(8));
            text.Span($"{model.InvoiceNumber}　");
            text.CurrentPageNumber();
            text.Span(" / ");
            text.TotalPages();
        });
    }

    /// <summary>宛名の欄を描く。</summary>
    /// <param name="container">描画先。</param>
    /// <param name="model">請求書の内容。</param>
    private static void Recipient(IContainer container, InvoiceModel model)
        => container.Column(column =>
        {
            column.Spacing(2);
            if (model.CustomerPostalCode is not null)
            {
                column.Item().Text($"〒{model.CustomerPostalCode}");
            }

            if (model.CustomerAddress is not null)
            {
                column.Item().Text(model.CustomerAddress);
            }

            column.Item().BorderBottom(1).PaddingBottom(2).Text($"{model.CustomerName}　{model.Honorific}").FontSize(12).Bold();
            column.Item().Text($"得意先コード：{model.CustomerCode}");
            column.Item().Text(model.PeriodFrom is { } from
                ? $"対象期間：{from:yyyy/MM/dd} ～ {model.ClosingDate:yyyy/MM/dd}"
                : $"対象期間：～ {model.ClosingDate:yyyy/MM/dd}");
        });

    /// <summary>前回請求額から今回請求額までの繰越の計算。</summary>
    /// <param name="container">描画先。</param>
    /// <param name="model">請求書の内容。</param>
    private static void Balance(IContainer container, InvoiceModel model)
        => container.Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                for (var i = 0; i < 5; i++)
                {
                    columns.RelativeColumn();
                }

                columns.RelativeColumn(1.4f);
            });

            (string Title, decimal Amount)[] cells =
            [
                ("前回請求額", model.PreviousAmount), (model.Receipts.Any(r => r.IsAdjustment) ? "御入金・調整額" : "御入金額", model.ReceiptAmount), ("繰越金額", model.CarriedOver),
                ("今回売上額", model.SalesAmount), ("消費税", model.TaxAmount), ("今回請求額", model.BilledAmount),
            ];
            foreach (var (title, _) in cells)
            {
                table.Cell().Border(0.5f).Background(Colors.Grey.Lighten3).Padding(3).AlignCenter().Text(title).Bold();
            }

            foreach (var (title, amount) in cells)
            {
                var text = table.Cell().Border(0.5f).Padding(4).AlignRight().Text($"{amount:N0}");
                if (title == "今回請求額")
                {
                    text.FontSize(13).Bold();
                }
            }
        });

    /// <summary>伝票と入金の明細の表を描く。</summary>
    /// <param name="container">描画先。</param>
    /// <param name="model">請求書の内容。</param>
    private static void Details(IContainer container, InvoiceModel model)
        => container.Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.ConstantColumn(54);
                columns.ConstantColumn(62);
                columns.RelativeColumn();
                columns.ConstantColumn(52);
                columns.ConstantColumn(44);
                columns.ConstantColumn(60);
                columns.ConstantColumn(68);
            });

            table.Header(header =>
            {
                foreach (var (title, right) in new[]
                {
                    ("日付", false), ("伝票番号", false), ("内容", false), ("数量", true), ("単位", false), ("単価", true), ("金額", true),
                })
                {
                    var cell = header.Cell().BorderBottom(1).Background(Colors.Grey.Lighten4).Padding(3);
                    (right ? cell.AlignRight() : cell).Text(title).Bold();
                }
            });

            static IContainer Cell(IContainer c) => c.BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(3);

            foreach (var receipt in model.Receipts)
            {
                table.Cell().Element(Cell).Text($"{receipt.ReceiptDate:yy/MM/dd}");
                table.Cell().Element(Cell).Text(string.Empty);
                // 調整（貸倒れ）は入金ではないので、「御入金」とは書かない。
                table.Cell().Element(Cell).Text(receipt.IsAdjustment ? receipt.Description : $"御入金　{receipt.Description}");
                table.Cell().Element(Cell).Text(string.Empty);
                table.Cell().Element(Cell).Text(string.Empty);
                table.Cell().Element(Cell).Text(string.Empty);
                table.Cell().Element(Cell).AlignRight().Text($"{receipt.Amount:N0}");
            }

            if (model.Migration is { } migration)
            {
                table.Cell().Element(Cell).Text($"{migration.To:yy/MM/dd}");
                table.Cell().Element(Cell).Text(string.Empty);
                table.Cell().Element(Cell).Text($"移行前の売上（{migration.From:M/d}～{migration.To:M/d}・税込）");
                table.Cell().Element(Cell).Text(string.Empty);
                table.Cell().Element(Cell).Text(string.Empty);
                table.Cell().Element(Cell).Text(string.Empty);
                table.Cell().Element(Cell).AlignRight().Text($"{migration.Sales:N0}");
            }

            foreach (var slip in model.Slips)
            {
                for (var i = 0; i < slip.Lines.Count; i++)
                {
                    var line = slip.Lines[i];
                    var name = line.PrintedName;
                    if (slip.CustomerName is not null && i == 0)
                    {
                        name = $"【{slip.CustomerName}】{name}";
                    }

                    table.Cell().Element(Cell).Text(i == 0 ? $"{slip.SalesDate:yy/MM/dd}" : string.Empty);
                    table.Cell().Element(Cell).Text(i == 0 ? slip.SlipNumber : string.Empty);
                    table.Cell().Element(Cell).Text(name);
                    table.Cell().Element(Cell).AlignRight().Text(line.IsAdjustment ? string.Empty : line.Quantity.ToString("#,##0.#####"));
                    table.Cell().Element(Cell).Text(line.IsAdjustment ? string.Empty : line.Unit);
                    table.Cell().Element(Cell).AlignRight().Text(line.IsAdjustment ? string.Empty : line.UnitPrice.ToString("#,##0.###"));
                    table.Cell().Element(Cell).AlignRight().Text(line.Amount.ToString("N0"));
                }
            }
        });


    /// <summary>消費税と振込先の欄を描く。</summary>
    /// <param name="container">描画先。</param>
    /// <param name="model">請求書の内容。</param>
    private static void Summary(IContainer container, InvoiceModel model)
        => container.Row(row =>
        {
            row.RelativeItem().PaddingRight(12).Column(column =>
            {
                column.Spacing(3);
                column.Item().Text(model.HasInclusiveLines ? "明細の金額は税抜です。ただし、「内」の明細は税込です。" : "明細の金額は税抜です。");
                if (model.Migration is not null)
                {
                    column.Item().Text("移行前の売上は税込で、今回の内訳には含みません。");
                }
                if (model.Slips.Any(s => s.Lines.Any(l => l.IsReducedRate)))
                {
                    column.Item().Text("※は軽減税率の対象です。");
                }

                if (model.Taxes.Any(t => t.IsInclusive))
                {
                    column.Item().Text("「税込」の区分は、金額が税込で、消費税は、その金額に含まれる額です。");
                }

                if (model.TaxBasis == InvoiceTaxBasis.PerSlip)
                {
                    column.Item().Text("適格請求書は、伝票番号ごとの納品書です。");
                }
                else if (model.TaxBasis == InvoiceTaxBasis.Other)
                {
                    column.Item().Text("消費税は伝票ごとの計算を含みます。");
                }
            });

            row.ConstantItem(250).Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn();
                    columns.ConstantColumn(80);
                    columns.ConstantColumn(70);
                });

                static IContainer Cell(IContainer c) => c.Border(0.5f).Padding(3);
                table.Cell().Element(Cell).Text("今回の内訳").Bold();
                table.Cell().Element(Cell).AlignRight().Text(model.Taxes.Any(t => t.IsInclusive) ? "金額" : "税抜金額").Bold();
                table.Cell().Element(Cell).AlignRight().Text("消費税").Bold();
                foreach (var tax in model.Taxes)
                {
                    table.Cell().Element(Cell).Text(tax.AmountLabel);
                    table.Cell().Element(Cell).AlignRight().Text(tax.PrintedAmount.ToString("N0"));
                    table.Cell().Element(Cell).AlignRight().Text(tax.PrintedTax);
                }

                table.Cell().Element(Cell).Text(model.Taxes.Any(t => t.IsInclusive) ? "合計（税抜）" : "合計").Bold();
                table.Cell().Element(Cell).AlignRight().Text((model.SalesAmount - (model.Migration?.Sales ?? 0)).ToString("N0")).Bold();
                table.Cell().Element(Cell).AlignRight().Text(model.TaxAmount.ToString("N0")).Bold();
            });
        });
}
