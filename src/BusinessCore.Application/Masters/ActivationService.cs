using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Masters;

/// <summary>マスタを無効にする・有効に戻す（論理削除）。データは消さない。</summary>
/// <param name="db">データベース。</param>
public sealed class ActivationService(IAppDbContext db)
{
    /// <summary>マスタの有効・無効を切り替える。</summary>
    /// <typeparam name="T">マスタの型。</typeparam>
    /// <param name="id">マスタの Id。</param>
    /// <param name="active">有効にするなら true。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task SetActiveAsync<T>(int id, bool active, CancellationToken ct = default)
        where T : AuditableEntity, IActivatable
    {
        var item = await db.EntitySet<T>().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw NotFoundException.For<T>(id);
        if (item.IsActive == active)
        {
            return;
        }

        // 所属している有効な社員がいる部署は、無効にできない（無効な部署の権限が、そのまま残るのを防ぐ）。
        if (!active && item is Department && await db.Employees.AnyAsync(e => e.IsActive && e.DepartmentId == id, ct))
        {
            throw new DomainException("所属している有効な社員がいる部署は、無効にできません。社員の部署を変えるか、社員を無効にしてから、無効にしてください。");
        }

        // 有効な口座が使っている支店は、無効にできない（口座の入金先の銀行が使えなくなるのを防ぐ）。
        if (!active && item is BankBranch && await db.BankAccounts.AnyAsync(a => a.IsActive && a.BankBranchId == id, ct))
        {
            throw new DomainException("有効な口座がある銀行（支店）は、無効にできません。先に口座を無効にしてください。");
        }

        // 会社の既定の倉庫は、無効にできない（入荷などの倉庫の初期値が使えなくなるのを防ぐ）。
        if (!active && item is Warehouse && await db.CompanyProfiles.AnyAsync(c => c.DefaultWarehouseId == id, ct))
        {
            throw new DomainException("会社の既定の倉庫は、無効にできません。先に会社の設定で別の倉庫に変えてください。");
        }

        item.IsActive = active;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConcurrencyException();
        }
    }
}
