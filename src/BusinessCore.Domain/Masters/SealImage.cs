using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Masters;

/// <summary>
/// 電子印の画像。拡張子や申告された種類は信用せず、ファイルの先頭の内容で PNG / JPEG を判定する。
/// </summary>
public class SealImage : AuditableEntity
{
    /// <summary>画像ファイルの最大サイズ（バイト）。</summary>
    public const int MaxBytes = 200 * 1024;

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] JpegSignature = [0xFF, 0xD8, 0xFF];

    /// <summary>EF Core が読み込むためのコンストラクタ。</summary>
    private SealImage()
    {
    }

    /// <summary>画像の種類（image/png または image/jpeg）。</summary>
    public string ContentType { get; private set; } = string.Empty;

    /// <summary>画像のバイト列。</summary>
    public byte[] Content { get; private set; } = [];

    /// <summary>ファイルの内容を確かめて電子印を作る。</summary>
    /// <param name="content">画像ファイルのバイト列。</param>
    /// <returns>作成した電子印。</returns>
    public static SealImage Create(byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);

        if (content.Length == 0)
        {
            throw new DomainException("画像ファイルを選択してください。");
        }

        if (content.Length > MaxBytes)
        {
            throw new DomainException($"画像は{MaxBytes / 1024}KB以内にしてください。");
        }

        var contentType = content.AsSpan().StartsWith(PngSignature) ? "image/png"
            : content.AsSpan().StartsWith(JpegSignature) ? "image/jpeg"
            : throw new DomainException("PNG または JPEG の画像を選択してください。");

        return new SealImage { ContentType = contentType, Content = content };
    }
}
