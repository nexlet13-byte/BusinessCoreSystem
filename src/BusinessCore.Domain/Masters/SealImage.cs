using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Masters;

/// <summary>
/// 電子印の画像。拡張子や申告された種類は信用せず、ファイルの先頭の内容で PNG / JPEG を判定する。
/// </summary>
public class SealImage : AuditableEntity
{
    public const int MaxBytes = 200 * 1024;

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] JpegSignature = [0xFF, 0xD8, 0xFF];

    private SealImage()
    {
    }

    public string ContentType { get; private set; } = string.Empty;

    public byte[] Content { get; private set; } = [];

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
