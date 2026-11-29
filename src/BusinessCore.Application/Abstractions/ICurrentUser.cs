namespace BusinessCore.Application.Abstractions;

/// <summary>ログイン中のユーザー。監査項目（作成者・更新者）の記録に使う。</summary>
public interface ICurrentUser
{
    /// <summary>ユーザー名。未ログイン（バッチ・シード）の場合は "system"。</summary>
    string UserName { get; }
}
