using BusinessCore.Application.Abstractions;
using BusinessCore.Domain.Accounting;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Accounting;

/// <summary>勘定科目の一覧の1行。</summary>
/// <param name="Id">主キー。</param>
/// <param name="Code">コード。</param>
/// <param name="Name">名称。</param>
/// <param name="Category">区分。</param>
/// <param name="IsDebitNormal">通常の残高が借方か。</param>
/// <param name="IsSystem">仕訳の自動生成で使う科目か。</param>
public sealed record AccountListItem(int Id, string Code, string Name, AccountCategory Category, bool IsDebitNormal, bool IsSystem);

/// <summary>勘定科目マスタの照会。</summary>
/// <param name="db">データベース。</param>
public sealed class AccountService(IAppDbContext db)
{
    /// <summary>勘定科目の一覧を返す。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>区分と表示順に並べた一覧。</returns>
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
