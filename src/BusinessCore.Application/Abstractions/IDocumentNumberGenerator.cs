namespace BusinessCore.Application.Abstractions;

/// <summary>伝票の種類。</summary>
public enum DocumentType
{
    SalesOrder,
    SalesSlip,
    Journal,
    Invoice,
    Receipt,
}

/// <summary>
/// 伝票番号の採番。同時に登録しても重複しないように、データベースの SEQUENCE を使う。
/// 登録に失敗した場合は欠番になる（番号は再利用しない）。
/// </summary>
public interface IDocumentNumberGenerator
{
    Task<string> NextAsync(DocumentType type, CancellationToken cancellationToken = default);
}
