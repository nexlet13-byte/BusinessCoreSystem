namespace BusinessCore.Domain.Permissions;

/// <summary>権限を付ける機能（画面のまとまり）。値はDBに保存するので、変更しない。</summary>
public enum PermissionFeature
{
    Customers = 1,
    Products = 2,
    Units = 3,
    OrganizationMasters = 4,
    Holidays = 5,
    Company = 6,
    SalesOrders = 7,
    SalesSlips = 8,
    Invoices = 9,
    Receipts = 10,
    Ledgers = 11,
    Accounts = 12,
    Permissions = 13,
}

/// <summary>権限の操作。登録・変更か取消を許可すると、照会も使える。</summary>
public enum PermissionLevel
{
    View = 1,
    Edit = 2,
    Cancel = 3,
}

/// <summary>機能ごとの表示名と、設定できる操作。</summary>
public static class PermissionFeatures
{
    public static IReadOnlyList<PermissionFeature> All { get; } = Enum.GetValues<PermissionFeature>();

    public static string Label(PermissionFeature feature) => feature switch
    {
        PermissionFeature.Customers => "得意先・納入先",
        PermissionFeature.Products => "商品",
        PermissionFeature.Units => "単位・明細の区分",
        PermissionFeature.OrganizationMasters => "部署・社員",
        PermissionFeature.Holidays => "休日",
        PermissionFeature.Company => "会社",
        PermissionFeature.SalesOrders => "受注",
        PermissionFeature.SalesSlips => "出荷・売上",
        PermissionFeature.Invoices => "請求",
        PermissionFeature.Receipts => "入金",
        PermissionFeature.Ledgers => "仕訳・元帳・試算表",
        PermissionFeature.Accounts => "勘定科目",
        PermissionFeature.Permissions => "権限設定",
        _ => feature.ToString(),
    };

    public static string Label(PermissionLevel level) => level switch
    {
        PermissionLevel.View => "照会",
        PermissionLevel.Edit => "登録・変更",
        _ => "取消",
    };

    /// <summary>この機能で設定できる操作か（仕訳や勘定科目には登録・取消がない）。</summary>
    public static bool Supports(PermissionFeature feature, PermissionLevel level) => level switch
    {
        PermissionLevel.View => true,
        PermissionLevel.Edit => feature is not (PermissionFeature.Ledgers or PermissionFeature.Accounts),
        _ => feature is PermissionFeature.Customers or PermissionFeature.Products or PermissionFeature.Units
            or PermissionFeature.OrganizationMasters or PermissionFeature.Holidays or PermissionFeature.SalesOrders
            or PermissionFeature.SalesSlips or PermissionFeature.Invoices or PermissionFeature.Receipts,
    };
}
