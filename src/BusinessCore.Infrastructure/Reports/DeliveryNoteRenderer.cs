using BusinessCore.Application.Reports;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace BusinessCore.Infrastructure.Reports;

/// <summary>納品書の PDF（A4縦）。納品書、納品書（控）、受領書の順に出力する。</summary>
public sealed class DeliveryNoteRenderer : IDeliveryNoteRenderer
{
    /// <summary>帳票の種類。</summary>
    private enum Copy
    {
        /// <summary>納品書。</summary>
        DeliveryNote,
        /// <summary>納品書（控）。</summary>
        Duplicate,
        /// <summary>受領書。</summary>
        Receipt,
    }

    /// <inheritdoc/>
    public byte[] Render(DeliveryNoteModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        ReportParts.Initialize();
        return Document.Create(document =>
        {
            foreach (var copy in Enum.GetValues<Copy>())
            {
                document.Page(page => Compose(page, model, copy));
            }
        }).GeneratePdf();
    }

    /// <summary>帳票の表題を返す。</summary>
    /// <param name="copy">帳票の種類。</param>
    /// <returns>表題。</returns>
    private static string Title(Copy copy) => copy switch
    {
        Copy.DeliveryNote => "納品書",
        Copy.Duplicate => "納品書（控）",
        _ => "受領書",
    };

    /// <summary>1ページ分の内容を組み立てる。</summary>
    /// <param name="page">ページ。</param>
    /// <param name="model">納品書の内容。</param>
    /// <param name="copy">帳票の種類。</param>
    private static void Compose(PageDescriptor page, DeliveryNoteModel model, Copy copy)
    {
        page.Size(PageSizes.A4);
        page.Margin(32);
        page.DefaultTextStyle(style => style.FontFamily(ReportParts.FontName).FontSize(9));

        page.Header().PaddingBottom(8).Row(row =>
        {
            row.RelativeItem().Text(Title(copy)).FontSize(18).Bold();
            row.ConstantItem(180).AlignRight().Column(column =>
            {
                column.Item().AlignRight().Text($"伝票番号　{model.SlipNumber}");
                column.Item().AlignRight().Text($"納品日　{model.ShipmentDate:yyyy年M月d日}");
                if (model.OrderNumber.Length > 0)
                {
                    column.Item().AlignRight().Text($"受注番号　{model.OrderNumber}");
                }
            });
        });

        // 書類ごとに「ページ/総ページ」を振るため、区画に名前を付ける。
        var section = copy.ToString();
        page.Content().Section(section).Column(column =>
        {
            column.Spacing(10);
            column.Item().Row(row =>
            {
                row.RelativeItem().PaddingRight(12).Element(c => Recipient(c, model, copy));
                if (copy == Copy.Receipt)
                {
                    row.ConstantItem(230).Element(ReceiptStamp);
                }
                else
                {
                    row.ConstantItem(230).Element(c => ReportParts.Issuer(c, model.Issuer, model.StaffName, model.Seals));
                }
            });
            column.Item().Text(copy == Copy.Receipt ? "下記のとおり受領いたしました。" : "下記のとおり納品いたします。");
            column.Item().Background(Colors.Grey.Lighten3).Padding(6).Row(row =>
            {
                row.RelativeItem().Text("税込合計金額").Bold();
                row.ConstantItem(160).AlignRight().Text($"{model.AmountIncludingTax:N0} 円").FontSize(14).Bold();
            });
            column.Item().Element(c => Lines(c, model));
            column.Item().ShowEntire().Element(c => Summary(c, model, copy));
        });

        page.Footer().AlignCenter().Text(text =>
        {
            text.DefaultTextStyle(style => style.FontSize(8));
            text.Span($"{model.SlipNumber}　{Title(copy)}　");
            text.PageNumberWithinSection(section);
            text.Span(" / ");
            text.TotalPagesWithinSection(section);
        });
    }

    /// <summary>宛名。受領書は得意先が自社に返す書類なので、宛先は自社になる。</summary>
    /// <param name="container">描画先。</param>
    /// <param name="model">納品書の内容。</param>
    /// <param name="copy">帳票の種類。</param>
    private static void Recipient(IContainer container, DeliveryNoteModel model, Copy copy)
        => container.Column(column =>
        {
            column.Spacing(2);
            if (copy == Copy.Receipt)
            {
                column.Item().BorderBottom(1).PaddingBottom(2).Text($"{model.Issuer.Name}　御中").FontSize(12).Bold();
                column.Item().PaddingTop(4).Text($"得意先：{model.CustomerName}（{model.CustomerCode}）");
                if (model.StaffName is not null)
                {
                    column.Item().Text($"弊社担当：{model.StaffName}");
                }
            }
            else
            {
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
            }

            if (model.DeliveryName is not null)
            {
                column.Item().PaddingTop(6).Text($"納入先：{model.DeliveryName}").Bold();
                var address = string.Join('　', new[]
                {
                    model.DeliveryPostalCode is null ? null : $"〒{model.DeliveryPostalCode}",
                    model.DeliveryAddress,
                    model.DeliveryPhone is null ? null : $"TEL {model.DeliveryPhone}",
                }.Where(v => v is not null));
                if (address.Length > 0)
                {
                    column.Item().Text(address);
                }
            }
        });

    /// <summary>明細の表を描く。</summary>
    /// <param name="container">描画先。</param>
    /// <param name="model">納品書の内容。</param>
    private static void Lines(IContainer container, DeliveryNoteModel model)
        => container.Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.ConstantColumn(22);
                columns.ConstantColumn(60);
                columns.RelativeColumn();
                columns.ConstantColumn(54);
                columns.ConstantColumn(44);
                columns.ConstantColumn(64);
                columns.ConstantColumn(70);
            });

            // 明細が次のページに続くときも見出しを繰り返す。
            table.Header(header =>
            {
                foreach (var (title, right) in new[]
                {
                    ("行", false), ("商品コード", false), ("商品名", false), ("数量", true), ("単位", false),
                    ("単価", true), (model.HasInclusiveLines ? "金額" : "金額（税抜）", true),
                })
                {
                    var cell = header.Cell().BorderBottom(1).Background(Colors.Grey.Lighten4).Padding(3);
                    (right ? cell.AlignRight() : cell).Text(title).Bold();
                }
            });

            foreach (var line in model.Lines)
            {
                static IContainer Cell(IContainer c) => c.BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(3);
                table.Cell().Element(Cell).Text($"{line.LineNo}");
                table.Cell().Element(Cell).Text(line.ProductCode);
                table.Cell().Element(Cell).Text(line.PrintedName);
                table.Cell().Element(Cell).AlignRight().Text(line.IsAdjustment ? string.Empty : line.Quantity.ToString("#,##0.#####"));
                table.Cell().Element(Cell).Text(line.IsAdjustment ? string.Empty : line.Unit);
                table.Cell().Element(Cell).AlignRight().Text(line.IsAdjustment ? string.Empty : line.UnitPrice.ToString("#,##0.###"));
                table.Cell().Element(Cell).AlignRight().Text(line.Amount.ToString("N0"));
            }
        });

    /// <summary>合計と消費税の欄を描く。</summary>
    /// <param name="container">描画先。</param>
    /// <param name="model">納品書の内容。</param>
    /// <param name="copy">帳票の種類。</param>
    private static void Summary(IContainer container, DeliveryNoteModel model, Copy copy)
        => container.Row(row =>
        {
            row.RelativeItem().PaddingRight(12).Column(column =>
            {
                column.Spacing(3);
                if (model.Lines.Any(l => l.IsReducedRate))
                {
                    column.Item().Text("※は軽減税率の対象です。");
                }

                if (model.HasInclusiveLines)
                {
                    column.Item().Text("内は、単価・金額が税込の明細です。");
                }

                if (model.Taxes.Any(t => t.IsInclusive))
                {
                    column.Item().Text("「税込」の区分は、金額が税込で、消費税は、その金額に含まれる額です。");
                }

                if (!model.IsQualifiedInvoice)
                {
                    column.Item().Text("消費税額は参考です。請求書で計算して確定します。");
                }
                else if (copy != Copy.Receipt)
                {
                    column.Item().Text("この納品書は適格請求書です。");
                }

                if (model.Note is not null)
                {
                    column.Item().Text($"備考：{model.Note}");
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
                table.Cell().Element(Cell).Text("区分").Bold();
                table.Cell().Element(Cell).AlignRight().Text(model.Taxes.Any(t => t.IsInclusive) ? "金額" : "税抜金額").Bold();
                table.Cell().Element(Cell).AlignRight().Text("消費税").Bold();
                foreach (var tax in model.Taxes)
                {
                    table.Cell().Element(Cell).Text(tax.AmountLabel);
                    table.Cell().Element(Cell).AlignRight().Text(tax.PrintedAmount.ToString("N0"));
                    table.Cell().Element(Cell).AlignRight().Text(tax.PrintedTax);
                }

                table.Cell().Element(Cell).Text(model.Taxes.Any(t => t.IsInclusive) ? "合計（税抜）" : "合計").Bold();
                table.Cell().Element(Cell).AlignRight().Text(model.AmountExcludingTax.ToString("N0")).Bold();
                table.Cell().Element(Cell).AlignRight().Text(model.TaxAmount.ToString("N0")).Bold();
            });
        });

    /// <summary>受領印の欄を描く。</summary>
    /// <param name="container">描画先。</param>
    private static void ReceiptStamp(IContainer container)
        => container.Row(row =>
        {
            row.RelativeItem().Border(0.5f).Height(64).Padding(4).Text("受領日　　　　年　　月　　日");
            row.ConstantItem(70).Border(0.5f).Height(64).AlignCenter().PaddingTop(4).Text("受領印");
        });
}
