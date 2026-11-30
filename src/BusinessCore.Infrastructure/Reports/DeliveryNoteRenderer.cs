using BusinessCore.Application.Reports;
using QuestPDF.Drawing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace BusinessCore.Infrastructure.Reports;

/// <summary>
/// 納品書の PDF（A4縦）。納品書、納品書（控）、受領書の順に出力する。
/// 日本語フォントはサーバーにないことがあるため、同梱の Noto Sans JP を使う。
/// </summary>
public sealed class DeliveryNoteRenderer : IDeliveryNoteRenderer
{
    private const string FontName = "Noto Sans JP";

    private enum Copy
    {
        DeliveryNote,
        Duplicate,
        Receipt,
    }

    static DeliveryNoteRenderer()
    {
        // 年間売上100万米ドル未満の組織と個人は Community ライセンスで利用できる。
        QuestPDF.Settings.License = LicenseType.Community;
        var assembly = typeof(DeliveryNoteRenderer).Assembly;
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.EndsWith(".otf", StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            FontManager.RegisterFontFromStream(stream);
        }
    }

    public byte[] Render(DeliveryNoteModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return Document.Create(document =>
        {
            foreach (var copy in Enum.GetValues<Copy>())
            {
                document.Page(page => Compose(page, model, copy));
            }
        }).GeneratePdf();
    }

    private static string Title(Copy copy) => copy switch
    {
        Copy.DeliveryNote => "納品書",
        Copy.Duplicate => "納品書（控）",
        _ => "受領書",
    };

    private static void Compose(PageDescriptor page, DeliveryNoteModel model, Copy copy)
    {
        page.Size(PageSizes.A4);
        page.Margin(32);
        page.DefaultTextStyle(style => style.FontFamily(FontName).FontSize(9));

        page.Header().PaddingBottom(8).Row(row =>
        {
            row.RelativeItem().Text(Title(copy)).FontSize(18).Bold();
            row.ConstantItem(180).AlignRight().Column(column =>
            {
                column.Item().AlignRight().Text($"伝票番号　{model.SlipNumber}");
                column.Item().AlignRight().Text($"納品日　{model.ShipmentDate:yyyy年M月d日}");
                column.Item().AlignRight().Text($"受注番号　{model.OrderNumber}");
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
                    row.ConstantItem(230).Element(c => IssuerBlock(c, model));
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

    /// <summary>発行者と印影欄（納品書と控）。</summary>
    private static void IssuerBlock(IContainer container, DeliveryNoteModel model)
    {
        var issuer = model.Issuer;
        container.Column(column =>
        {
            column.Spacing(1);
            column.Item().Row(row =>
            {
                row.RelativeItem().Column(info =>
                {
                    info.Item().Text(issuer.Name).FontSize(11).Bold();
                    foreach (var line in new[]
                    {
                        issuer.Representative,
                        issuer.PostalCode is null ? null : $"〒{issuer.PostalCode}",
                        issuer.Address,
                        issuer.Address2,
                        issuer.Phone is null ? null : $"TEL {issuer.Phone}",
                        issuer.Fax is null ? null : $"FAX {issuer.Fax}",
                        issuer.RegistrationNumber is null ? null : $"登録番号 {issuer.RegistrationNumber}",
                        model.StaffName is null ? null : $"担当 {model.StaffName}",
                    })
                    {
                        if (line is not null)
                        {
                            info.Item().Text(line);
                        }
                    }
                });

                if (model.Seals.Company is { } companySeal)
                {
                    row.ConstantItem(56).Height(56).Image(companySeal).FitArea();
                }
            });

            if (model.Seals.StaffBox)
            {
                column.Item().PaddingTop(4).AlignRight().Width(48).Column(box =>
                {
                    box.Item().Border(0.5f).AlignCenter().Text("担当").FontSize(7);
                    var cell = box.Item().Border(0.5f).Height(44).Padding(2);
                    if (model.Seals.Staff is { } staffSeal)
                    {
                        cell.Image(staffSeal).FitArea();
                    }
                });
            }
        });
    }

    private static void Lines(IContainer container, DeliveryNoteModel model)
        => container.Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.ConstantColumn(22);
                columns.ConstantColumn(60);
                columns.RelativeColumn();
                columns.ConstantColumn(50);
                columns.ConstantColumn(30);
                columns.ConstantColumn(64);
                columns.ConstantColumn(70);
            });

            // 明細が次のページに続くときも見出しを繰り返す。
            table.Header(header =>
            {
                foreach (var (title, right) in new[]
                {
                    ("行", false), ("商品コード", false), ("商品名", false), ("数量", true), ("単位", false),
                    ("単価", true), ("金額（税抜）", true),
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
                table.Cell().Element(Cell).Text(line.IsReducedRate ? $"{line.ProductName} ※" : line.ProductName);
                table.Cell().Element(Cell).AlignRight().Text(line.Quantity.ToString("#,##0.##"));
                table.Cell().Element(Cell).Text(line.Unit);
                table.Cell().Element(Cell).AlignRight().Text(line.UnitPrice.ToString("#,##0.###"));
                table.Cell().Element(Cell).AlignRight().Text(line.Amount.ToString("N0"));
            }
        });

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
                table.Cell().Element(Cell).AlignRight().Text("税抜金額").Bold();
                table.Cell().Element(Cell).AlignRight().Text("消費税").Bold();
                foreach (var tax in model.Taxes)
                {
                    table.Cell().Element(Cell).Text($"{tax.Label} 対象");
                    table.Cell().Element(Cell).AlignRight().Text(tax.AmountExcludingTax.ToString("N0"));
                    table.Cell().Element(Cell).AlignRight().Text(tax.TaxAmount.ToString("N0"));
                }

                table.Cell().Element(Cell).Text("合計").Bold();
                table.Cell().Element(Cell).AlignRight().Text(model.AmountExcludingTax.ToString("N0")).Bold();
                table.Cell().Element(Cell).AlignRight().Text(model.TaxAmount.ToString("N0")).Bold();
            });
        });

    private static void ReceiptStamp(IContainer container)
        => container.Row(row =>
        {
            row.RelativeItem().Border(0.5f).Height(64).Padding(4).Text("受領日　　　　年　　月　　日");
            row.ConstantItem(70).Border(0.5f).Height(64).AlignCenter().PaddingTop(4).Text("受領印");
        });
}
