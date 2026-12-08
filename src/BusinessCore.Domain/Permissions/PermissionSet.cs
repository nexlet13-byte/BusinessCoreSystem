namespace BusinessCore.Domain.Permissions;

/// <summary>1つの機能に対する、照会・登録/変更・取消の許可。</summary>
public readonly record struct PermissionSet(bool View, bool Edit, bool Cancel)
{
    public static PermissionSet None => default;

    public static PermissionSet Full => new(true, true, true);

    public bool Allows(PermissionLevel level) => level switch
    {
        PermissionLevel.View => View,
        PermissionLevel.Edit => Edit,
        _ => Cancel,
    };

    /// <summary>機能で設定できない操作を外し、登録・変更か取消があれば照会も許可にする。</summary>
    public PermissionSet Normalize(PermissionFeature feature)
    {
        var edit = Edit && PermissionFeatures.Supports(feature, PermissionLevel.Edit);
        var cancel = Cancel && PermissionFeatures.Supports(feature, PermissionLevel.Cancel);
        return new PermissionSet(View || edit || cancel, edit, cancel);
    }
}

/// <summary>社員ごとの上書き。null は「部署に従う」、true は許可、false は禁止。</summary>
public readonly record struct PermissionOverride(bool? View, bool? Edit, bool? Cancel)
{
    public bool IsEmpty => View is null && Edit is null && Cancel is null;
}
