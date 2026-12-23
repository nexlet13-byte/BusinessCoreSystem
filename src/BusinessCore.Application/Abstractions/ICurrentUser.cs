namespace BusinessCore.Application.Abstractions;

/// <summary>ログイン中のユーザー。監査項目（作成者・更新者）の記録と、権限の判定に使う。</summary>
public interface ICurrentUser
{
    /// <summary>ユーザー名。未ログイン（バッチ・シード）の場合は "system"。</summary>
    string UserName { get; }

    /// <summary>管理者か。管理者は、権限の設定に関係なくすべての機能を使える。</summary>
    bool IsAdministrator { get; }

    /// <summary>API トークンで認証された連携用アカウントの Id。画面のログインユーザーや未ログインは null。</summary>
    int? ApiClientId { get; }
}
