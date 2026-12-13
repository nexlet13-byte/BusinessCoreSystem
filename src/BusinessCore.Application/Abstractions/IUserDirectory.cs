namespace BusinessCore.Application.Abstractions;

/// <summary>担当者として選べるユーザー。</summary>
/// <param name="UserName">ログインユーザー名。</param>
/// <param name="DisplayName">表示名。</param>
public sealed record UserOption(string UserName, string DisplayName);

/// <summary>担当者として選べるユーザーの一覧。ユーザー管理の実装（Identity）はインフラ側にある。</summary>
public interface IUserDirectory
{
    /// <summary>ユーザーの一覧を返す。</summary>
    /// <param name="cancellationToken">キャンセル通知。</param>
    /// <returns>ユーザーの一覧。</returns>
    Task<IReadOnlyList<UserOption>> ListAsync(CancellationToken cancellationToken = default);
}
