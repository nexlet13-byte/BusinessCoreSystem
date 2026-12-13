using BusinessCore.Application.Abstractions;
using BusinessCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Infrastructure.Identity;

/// <summary>ASP.NET Core Identity のユーザーから、担当者の候補を返す。</summary>
/// <param name="db">データベース。</param>
public sealed class UserDirectory(BusinessCoreDbContext db) : IUserDirectory
{
    /// <inheritdoc/>
    public async Task<IReadOnlyList<UserOption>> ListAsync(CancellationToken cancellationToken = default)
        => await db.Users.AsNoTracking()
            .OrderBy(u => u.UserName)
            .Select(u => new UserOption(u.UserName!, u.DisplayName))
            .ToListAsync(cancellationToken);
}
