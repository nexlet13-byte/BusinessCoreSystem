namespace BusinessCore.Domain.Permissions;

/// <summary>1つの機能に対する、照会・登録/変更・取消の許可。</summary>
/// <param name="View">照会できる。</param>
/// <param name="Edit">登録・変更できる。</param>
/// <param name="Cancel">取消できる。</param>
public readonly record struct PermissionSet(bool View, bool Edit, bool Cancel)
{
    /// <summary>何も許可しない。</summary>
    public static PermissionSet None => default;

    /// <summary>すべて許可する。</summary>
    public static PermissionSet Full => new(true, true, true);

    /// <summary>指定した操作が許可されているかを返す。</summary>
    /// <param name="level">操作の種類。</param>
    /// <returns>許可されていれば true。</returns>
    public bool Allows(PermissionLevel level) => level switch
    {
        PermissionLevel.View => View,
        PermissionLevel.Edit => Edit,
        _ => Cancel,
    };

    /// <summary>機能で設定できない操作を外し、登録・変更か取消があれば照会も許可にする。</summary>
    /// <param name="feature">対象の機能。</param>
    /// <returns>整えた許可の組み合わせ。</returns>
    public PermissionSet Normalize(PermissionFeature feature)
    {
        var edit = Edit && PermissionFeatures.Supports(feature, PermissionLevel.Edit);
        var cancel = Cancel && PermissionFeatures.Supports(feature, PermissionLevel.Cancel);
        return new PermissionSet(View || edit || cancel, edit, cancel);
    }
}

/// <summary>社員ごとの上書き。null は「部署に従う」、true は許可、false は禁止。</summary>
/// <param name="View">照会の上書き。</param>
/// <param name="Edit">登録・変更の上書き。</param>
/// <param name="Cancel">取消の上書き。</param>
public readonly record struct PermissionOverride(bool? View, bool? Edit, bool? Cancel)
{
    /// <summary>どの操作も上書きしていないか。</summary>
    public bool IsEmpty => View is null && Edit is null && Cancel is null;
}
