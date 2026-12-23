using BusinessCore.Domain.Common;
using BusinessCore.Domain.Permissions;

namespace BusinessCore.Domain.Integration;

/// <summary>連携用アカウントの権限（機能ごとに1行）。社員の権限と同じ「機能 × 照会・登録・取消」の形。</summary>
public class ApiClientAccessRule : AuditableEntity
{
    /// <summary>連携用アカウントの Id。</summary>
    public int ApiClientId { get; set; }

    /// <summary>対象の機能。</summary>
    public PermissionFeature Feature { get; set; }

    /// <summary>照会できる。</summary>
    public bool CanView { get; set; }

    /// <summary>登録・変更できる。</summary>
    public bool CanEdit { get; set; }

    /// <summary>取消できる。</summary>
    public bool CanCancel { get; set; }

    /// <summary>3つの許可をまとめた値にする。</summary>
    /// <returns>この行の権限。</returns>
    public PermissionSet ToSet() => new(CanView, CanEdit, CanCancel);
}
