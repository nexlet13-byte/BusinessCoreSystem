using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Permissions;

/// <summary>部署の標準の権限。機能ごとに1行。</summary>
public class DepartmentAccessRule : AuditableEntity
{
    public int DepartmentId { get; set; }

    public PermissionFeature Feature { get; set; }

    public bool CanView { get; set; }

    public bool CanEdit { get; set; }

    public bool CanCancel { get; set; }

    public PermissionSet ToSet() => new(CanView, CanEdit, CanCancel);
}
