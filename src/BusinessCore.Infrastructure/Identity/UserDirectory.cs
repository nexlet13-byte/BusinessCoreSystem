using BusinessCore.Application.Abstractions;
using BusinessCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Infrastructure.Identity;

public sealed class UserDirectory(BusinessCoreDbContext db) : IUserDirectory
{
    public async Task<IReadOnlyList<UserOption>> ListAsync(CancellationToken cancellationToken = default)
        => await db.Users.AsNoTracking()
            .OrderBy(u => u.UserName)
            .Select(u => new UserOption(u.UserName!, u.DisplayName))
            .ToListAsync(cancellationToken);
}
