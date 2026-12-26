using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Masters;

/// <summary>倉庫マスタ。在庫を置く場所。</summary>
public class Warehouse : AuditableEntity, IActivatable
{
    /// <summary>倉庫コードの最大文字数。</summary>
    public const int CodeMaxLength = 10;

    /// <summary>倉庫名の最大文字数。</summary>
    public const int NameMaxLength = 50;

    /// <summary>倉庫コード。</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>倉庫名。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>有効かどうか。無効にした倉庫は、新しい伝票では選べない。</summary>
    public bool IsActive { get; set; } = true;
}
