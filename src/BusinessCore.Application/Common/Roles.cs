namespace BusinessCore.Application.Common;

/// <summary>ユーザーのロール。管理者だけを持ち、それ以外の権限は、部署と社員の権限（権限設定）で決める。</summary>
public static class Roles
{
    /// <summary>管理者：すべての操作と、権限の設定。設定に関係なく締め出されない。</summary>
    public const string Admin = "Admin";
}
