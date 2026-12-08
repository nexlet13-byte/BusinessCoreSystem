using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Masters;

/// <summary>コードと名称だけを持つマスタ（単位など）の共通部分。</summary>
public abstract class CodeMaster : AuditableEntity, IActivatable
{
    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public bool IsActive { get; set; } = true;
}
