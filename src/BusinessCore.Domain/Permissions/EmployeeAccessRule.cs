using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Permissions;

/// <summary>社員ごとの権限の上書き。機能ごとに1行。null は「部署に従う」、true は許可、false は禁止。</summary>
public class EmployeeAccessRule : AuditableEntity
{
    /// <summary>社員の Id。</summary>
    public int EmployeeId { get; set; }

    /// <summary>対象の機能。</summary>
    public PermissionFeature Feature { get; set; }

    /// <summary>照会の上書き（null は部署に従う）。</summary>
    public bool? CanView { get; set; }

    /// <summary>登録・変更の上書き（null は部署に従う）。</summary>
    public bool? CanEdit { get; set; }

    /// <summary>取消の上書き（null は部署に従う）。</summary>
    public bool? CanCancel { get; set; }

    /// <summary>3つの上書きをまとめた値にする。</summary>
    /// <returns>この行の上書きの組み合わせ。</returns>
    public PermissionOverride ToOverride() => new(CanView, CanEdit, CanCancel);
}
