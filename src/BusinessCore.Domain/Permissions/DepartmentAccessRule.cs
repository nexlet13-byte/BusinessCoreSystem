using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Permissions;

/// <summary>部署の標準の権限。機能ごとに1行。</summary>
public class DepartmentAccessRule : AuditableEntity
{
    /// <summary>部署の Id。</summary>
    public int DepartmentId { get; set; }

    /// <summary>対象の機能。</summary>
    public PermissionFeature Feature { get; set; }

    /// <summary>照会を許可する。</summary>
    public bool CanView { get; set; }

    /// <summary>登録・変更を許可する。</summary>
    public bool CanEdit { get; set; }

    /// <summary>取消を許可する。</summary>
    public bool CanCancel { get; set; }

    /// <summary>3つの許可をまとめた値にする。</summary>
    /// <returns>この行の許可の組み合わせ。</returns>
    public PermissionSet ToSet() => new(CanView, CanEdit, CanCancel);
}
