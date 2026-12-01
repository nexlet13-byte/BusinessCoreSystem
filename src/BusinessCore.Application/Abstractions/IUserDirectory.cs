namespace BusinessCore.Application.Abstractions;

public sealed record UserOption(string UserName, string DisplayName);

/// <summary>担当者として選べるユーザーの一覧。ユーザー管理の実装（Identity）はインフラ側にある。</summary>
public interface IUserDirectory
{
    Task<IReadOnlyList<UserOption>> ListAsync(CancellationToken cancellationToken = default);
}
