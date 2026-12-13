namespace BusinessCore.Domain.Common;

/// <summary>
/// 全エンティティ共通の監査項目と楽観ロック用の行バージョン。
/// 値の設定は Infrastructure の SaveChanges インターセプターが行う。
/// </summary>
public abstract class AuditableEntity
{
    /// <summary>主キー。</summary>
    public int Id { get; set; }

    /// <summary>登録日時。</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>登録したユーザー名。</summary>
    public string CreatedBy { get; set; } = string.Empty;

    /// <summary>最後に更新した日時（未更新は null）。</summary>
    public DateTime? UpdatedAt { get; set; }

    /// <summary>最後に更新したユーザー名（未更新は null）。</summary>
    public string? UpdatedBy { get; set; }

    /// <summary>楽観ロック用の行バージョン。</summary>
    public byte[] RowVersion { get; set; } = [];
}
