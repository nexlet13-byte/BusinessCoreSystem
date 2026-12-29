namespace BusinessCore.Domain.Permissions;

/// <summary>権限を付ける機能（画面のまとまり）。値はDBに保存するので、変更しない。</summary>
public enum PermissionFeature
{
    /// <summary>得意先・納入先。</summary>
    Customers = 1,
    /// <summary>商品。</summary>
    Products = 2,
    /// <summary>単位・明細の区分。</summary>
    Units = 3,
    /// <summary>部署・社員。</summary>
    OrganizationMasters = 4,
    /// <summary>休日。</summary>
    Holidays = 5,
    /// <summary>会社。</summary>
    Company = 6,
    /// <summary>受注。</summary>
    SalesOrders = 7,
    /// <summary>出荷・売上。</summary>
    SalesSlips = 8,
    /// <summary>請求。</summary>
    Invoices = 9,
    /// <summary>入金。</summary>
    Receipts = 10,
    /// <summary>仕訳・元帳・試算表。</summary>
    Ledgers = 11,
    /// <summary>勘定科目。</summary>
    Accounts = 12,
    /// <summary>権限設定。</summary>
    Permissions = 13,
    /// <summary>仕入先。</summary>
    Suppliers = 14,
    /// <summary>倉庫。</summary>
    Warehouses = 15,
    /// <summary>発注。</summary>
    PurchaseOrders = 16,
    /// <summary>入荷。</summary>
    Receivings = 17,
    /// <summary>仕入。</summary>
    Purchases = 18,
    /// <summary>在庫。</summary>
    Inventory = 19,
    /// <summary>棚卸。</summary>
    Stocktakes = 20,
    /// <summary>支払。</summary>
    Payments = 21,
    /// <summary>原価（原価単価・粗利を見られる。照会だけで使う）。</summary>
    Costs = 22,
    /// <summary>給与仕訳（勤怠システムから送る給与・預り金の仕訳）。</summary>
    PayrollJournals = 23,
}

/// <summary>権限の操作。登録・変更か取消を許可すると、照会も使える。</summary>
public enum PermissionLevel
{
    /// <summary>照会。</summary>
    View = 1,
    /// <summary>登録・変更。</summary>
    Edit = 2,
    /// <summary>取消。</summary>
    Cancel = 3,
}

/// <summary>機能ごとの表示名と、設定できる操作。</summary>
public static class PermissionFeatures
{
    /// <summary>すべての機能。</summary>
    public static IReadOnlyList<PermissionFeature> All { get; } = Enum.GetValues<PermissionFeature>();

    /// <summary>機能の表示名を返す。</summary>
    /// <param name="feature">機能。</param>
    /// <returns>表示名（定義のない値は、そのままの文字列）。</returns>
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
        PermissionFeature.Receipts => "入金・銀行・口座",
        PermissionFeature.Ledgers => "仕訳・元帳・試算表",
        PermissionFeature.Accounts => "勘定科目",
        PermissionFeature.Permissions => "権限設定",
        PermissionFeature.Suppliers => "仕入先",
        PermissionFeature.Warehouses => "倉庫",
        PermissionFeature.PurchaseOrders => "発注",
        PermissionFeature.Receivings => "入荷",
        PermissionFeature.Purchases => "仕入",
        PermissionFeature.Inventory => "在庫",
        PermissionFeature.Stocktakes => "棚卸",
        PermissionFeature.Payments => "支払",
        PermissionFeature.Costs => "原価",
        PermissionFeature.PayrollJournals => "給与仕訳",
        _ => feature.ToString(),
    };

    /// <summary>操作の表示名を返す。</summary>
    /// <param name="level">操作。</param>
    /// <returns>表示名。</returns>
    public static string Label(PermissionLevel level) => level switch
    {
        PermissionLevel.View => "照会",
        PermissionLevel.Edit => "登録・変更",
        _ => "取消",
    };

    /// <summary>この機能で設定できる操作か（仕訳や勘定科目には登録・取消がない）。</summary>
    /// <param name="feature">機能。</param>
    /// <param name="level">操作。</param>
    /// <returns>設定できる操作なら true。</returns>
    public static bool Supports(PermissionFeature feature, PermissionLevel level) => level switch
    {
        PermissionLevel.View => true,
        PermissionLevel.Edit => feature is not (PermissionFeature.Ledgers or PermissionFeature.Accounts or PermissionFeature.Costs),
        _ => feature is PermissionFeature.Customers or PermissionFeature.Products or PermissionFeature.Units
            or PermissionFeature.OrganizationMasters or PermissionFeature.Holidays or PermissionFeature.SalesOrders
            or PermissionFeature.SalesSlips or PermissionFeature.Invoices or PermissionFeature.Receipts
            or PermissionFeature.Suppliers or PermissionFeature.Warehouses or PermissionFeature.PurchaseOrders
            or PermissionFeature.Receivings or PermissionFeature.Purchases or PermissionFeature.Payments or PermissionFeature.PayrollJournals,
    };
}
