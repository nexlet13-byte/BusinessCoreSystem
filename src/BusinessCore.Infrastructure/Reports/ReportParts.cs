using BusinessCore.Application.Reports;
using QuestPDF.Drawing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace BusinessCore.Infrastructure.Reports;

/// <summary>帳票に共通の部品（フォントの登録、一覧表の表のマスとページ番号、発行者と印影欄）。</summary>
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

    /// <summary>一覧表の見出しのマス。</summary>
    /// <param name="cell">マス。</param>
    /// <returns>装飾したマス。</returns>
    public static IContainer HeadingCell(IContainer cell)
        => cell.BorderBottom(0.8f).Background(Colors.Grey.Lighten3).PaddingVertical(3).PaddingHorizontal(2).AlignBottom();

    /// <summary>一覧表の明細のマス。</summary>
    /// <param name="cell">マス。</param>
    /// <returns>装飾したマス。</returns>
    public static IContainer BodyCell(IContainer cell)
        => cell.BorderBottom(0.25f).BorderColor(Colors.Grey.Lighten1).PaddingVertical(3).PaddingHorizontal(2);

    /// <summary>一覧表の小計・合計のマス（売掛金残高一覧表・年齢表・請求一覧表の小計と合計。売上集計は専用のマスを使う）。</summary>
    /// <param name="cell">マス。</param>
    /// <returns>装飾したマス。</returns>
    public static IContainer TotalCell(IContainer cell)
        => cell.BorderBottom(0.8f).Background(Colors.Grey.Lighten4).PaddingVertical(3).PaddingHorizontal(2);

    /// <summary>売上集計・売上明細一覧の、1段目の小計のマス（2段の集計で、合計より細い罫線にする）。ほかの一覧表の小計は <see cref="TotalCell"/> を使う。</summary>
    /// <param name="cell">マス。</param>
    /// <returns>装飾したマス。</returns>
    public static IContainer SubtotalCell(IContainer cell)
        => cell.BorderBottom(0.5f).Background(Colors.Grey.Lighten4).PaddingVertical(3).PaddingHorizontal(2);

    /// <summary>売上集計・売上明細一覧の合計のマス（見出しと同じ濃さ）。ほかの一覧表の合計は <see cref="TotalCell"/> を使う。</summary>
    /// <param name="cell">マス。</param>
    /// <returns>装飾したマス。</returns>
    public static IContainer GrandTotalCell(IContainer cell)
        => cell.BorderBottom(0.8f).Background(Colors.Grey.Lighten3).PaddingVertical(3).PaddingHorizontal(2);

    /// <summary>得意先元帳の見出しのマス。元帳は見出しが1行なので、下寄せにしていない（作ったときのまま）。</summary>
    /// <param name="cell">マス。</param>
    /// <returns>装飾したマス。</returns>
    public static IContainer CompactHeadingCell(IContainer cell)
        => cell.BorderBottom(0.8f).Background(Colors.Grey.Lighten3).PaddingVertical(3).PaddingHorizontal(2);

    /// <summary>得意先元帳の明細のマス。行が多いので、縦の余白を狭くする。</summary>
    /// <param name="cell">マス。</param>
    /// <returns>装飾したマス。</returns>
    public static IContainer CompactBodyCell(IContainer cell)
        => cell.BorderBottom(0.25f).BorderColor(Colors.Grey.Lighten1).PaddingVertical(2).PaddingHorizontal(2);

    /// <summary>得意先元帳の合計のマス。行が多いので、縦の余白を狭くする。</summary>
    /// <param name="cell">マス。</param>
    /// <returns>装飾したマス。</returns>
    public static IContainer CompactTotalCell(IContainer cell)
        => cell.BorderBottom(0.8f).Background(Colors.Grey.Lighten4).PaddingVertical(2).PaddingHorizontal(2);

    /// <summary>ページ下の中央に「現在のページ / 全ページ」を出す。</summary>
    /// <param name="page">ページ。</param>
    public static void PageNumberFooter(PageDescriptor page)
    {
        ArgumentNullException.ThrowIfNull(page);
        page.Footer().AlignCenter().Text(text =>
        {
            text.CurrentPageNumber();
            text.Span(" / ");
            text.TotalPages();
        });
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
