using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Masters;

/// <summary>コードと名称だけを持つマスタ（単位など）の共通部分。</summary>
public abstract class CodeMaster : AuditableEntity, IActivatable
{
    /// <summary>コード。</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>名称。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>有効かどうか。無効にしたマスタは、新しい伝票では選べない。</summary>
    public bool IsActive { get; set; } = true;
}
