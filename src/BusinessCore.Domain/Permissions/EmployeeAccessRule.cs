using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Permissions;

/// <summary>社員ごとの権限の上書き。機能ごとに1行。null は「部署に従う」、true は許可、false は禁止。</summary>
public class EmployeeAccessRule : AuditableEntity
{
    public int EmployeeId { get; set; }

    public PermissionFeature Feature { get; set; }

    public bool? CanView { get; set; }

    public bool? CanEdit { get; set; }

    public bool? CanCancel { get; set; }

    public PermissionOverride ToOverride() => new(CanView, CanEdit, CanCancel);
}
