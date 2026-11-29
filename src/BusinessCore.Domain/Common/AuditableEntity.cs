namespace BusinessCore.Domain.Common;

/// <summary>
/// 全エンティティ共通の監査項目と楽観ロック用の行バージョン。
/// 値の設定は Infrastructure の SaveChanges インターセプターが行う。
/// </summary>
public abstract class AuditableEntity
{
    public int Id { get; set; }

    public DateTime CreatedAt { get; set; }

    public string CreatedBy { get; set; } = string.Empty;

    public DateTime? UpdatedAt { get; set; }

    public string? UpdatedBy { get; set; }

    public byte[] RowVersion { get; set; } = [];
}
