using BusinessCore.Application.Abstractions;
using BusinessCore.Domain.Integration;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Integration;

/// <summary>認証できた連携用アカウント。</summary>
/// <param name="Id">連携用アカウントの Id。</param>
/// <param name="Name">連携名。</param>
public sealed record ApiClientIdentity(int Id, string Name);

/// <summary>API トークンの確認。ハッシュで引き当て、失効と有効期限を見て、最後に使った日時を残す。</summary>
/// <param name="db">データベース。</param>
/// <param name="timeProvider">今日の日付と現在時刻を決める時計。</param>
public sealed class ApiTokenValidator(IAppDbContext db, TimeProvider timeProvider)
{
    /// <summary>最後に使った日時を書き換える間隔。リクエストのたびに書き込まないための間引き。</summary>
    internal static readonly TimeSpan LastUsedInterval = TimeSpan.FromMinutes(1);

    /// <summary>トークンを確認する。</summary>
    /// <param name="token">Authorization ヘッダーの Bearer トークン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>認証できた連携用アカウント。形が違う・不明・失効・期限切れなら null。</returns>
    public async Task<ApiClientIdentity?> ValidateAsync(string? token, CancellationToken ct = default)
    {
        if (!ApiToken.LooksValid(token))
        {
            return null;
        }

        var hash = ApiToken.Hash(token!);
        var client = await db.ApiClients.AsNoTracking().SingleOrDefaultAsync(c => c.TokenHash == hash, ct);
        if (client is null || !client.IsUsableOn(timeProvider.Today()))
        {
            return null;
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (client.LastUsedAt is null || now - client.LastUsedAt >= LastUsedInterval)
        {
            // 監査項目や行バージョンを動かさず、最後に使った日時だけを書く（同時に使われても競合にしない）。
            await db.ApiClients.Where(c => c.Id == client.Id).ExecuteUpdateAsync(s => s.SetProperty(c => c.LastUsedAt, now), ct);
        }

        return new ApiClientIdentity(client.Id, client.Name);
    }
}
