namespace BusinessCore.Application.Common;

/// <summary>ユーザーのロール（職務）。職務分掌を画面の権限で表す。</summary>
public static class Roles
{
    /// <summary>管理者：すべての操作。</summary>
    public const string Admin = "Admin";

    /// <summary>営業：得意先・商品・受注・出荷。</summary>
    public const string Sales = "Sales";

    /// <summary>経理：請求・入金・仕訳・勘定科目・自社情報。</summary>
    public const string Accounting = "Accounting";

    public const string SalesOrAdmin = Sales + "," + Admin;

    public const string AccountingOrAdmin = Accounting + "," + Admin;

    public static string DisplayName(string role) => role switch
    {
        Admin => "管理者",
        Sales => "営業",
        Accounting => "経理",
        _ => role,
    };
}
