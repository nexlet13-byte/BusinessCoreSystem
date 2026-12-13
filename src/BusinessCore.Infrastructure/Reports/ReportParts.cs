using BusinessCore.Application.Reports;
using QuestPDF.Drawing;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

namespace BusinessCore.Infrastructure.Reports;

/// <summary>帳票に共通の部品（フォントの登録、発行者と印影欄）。</summary>
internal static class ReportParts
{
    /// <summary>帳票で使うフォント名。</summary>
    public const string FontName = "Noto Sans JP";

    /// <summary>帳票の描画ライブラリのライセンスと、フォントを設定する。</summary>
    static ReportParts()
    {
        // 年間売上100万米ドル未満の組織と個人は Community ライセンスで利用できる。
        QuestPDF.Settings.License = LicenseType.Community;

        // 日本語フォントはサーバーにないことがあるため、同梱の Noto Sans JP を使う。
        var assembly = typeof(ReportParts).Assembly;
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.EndsWith(".otf", StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            FontManager.RegisterFontFromStream(stream);
        }
    }

    /// <summary>帳票を作る前に呼び、ライセンスとフォントの登録を済ませる。</summary>
    public static void Initialize()
    {
    }

    /// <summary>発行者の情報と、社印・担当者印の欄。</summary>
    /// <param name="container">描画先。</param>
    /// <param name="issuer">発行者。</param>
    /// <param name="staffName">担当者名。</param>
    /// <param name="seals">印影。</param>
    public static void Issuer(IContainer container, DeliveryNoteIssuer issuer, string? staffName, DeliveryNoteSeals seals)
    {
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
                        staffName is null ? null : $"担当 {staffName}",
                    })
                    {
                        if (line is not null)
                        {
                            info.Item().Text(line);
                        }
                    }
                });

                if (seals.Company is { } companySeal)
                {
                    row.ConstantItem(56).Height(56).Image(companySeal).FitArea();
                }
            });

            if (seals.StaffBox)
            {
                column.Item().PaddingTop(4).AlignRight().Width(48).Column(box =>
                {
                    box.Item().Border(0.5f).AlignCenter().Text("担当").FontSize(7);
                    var cell = box.Item().Border(0.5f).Height(44).Padding(2);
                    if (seals.Staff is { } staffSeal)
                    {
                        cell.Image(staffSeal).FitArea();
                    }
                });
            }
        });
    }
}
