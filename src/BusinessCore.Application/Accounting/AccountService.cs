using BusinessCore.Application.Abstractions;
using BusinessCore.Domain.Accounting;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Accounting;

public sealed record AccountListItem(int Id, string Code, string Name, AccountCategory Category, bool IsDebitNormal, bool IsSystem);

/// <summary>勘定科目マスタの照会。</summary>
public sealed class AccountService(IAppDbContext db)
{
    public async Task<IReadOnlyList<AccountListItem>> ListAsync(CancellationToken ct = default)
    {
        var accounts = await db.Accounts.AsNoTracking()
            .OrderBy(a => a.Category).ThenBy(a => a.DisplayOrder).ThenBy(a => a.Code)
            .ToListAsync(ct);

        return accounts
            .Select(a => new AccountListItem(a.Id, a.Code, a.Name, a.Category, a.IsDebitNormal, a.IsSystem))
            .ToList();
    }
}
