using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Masters;

/// <summary>マスタを無効にする・有効に戻す（論理削除）。データは消さない。</summary>
public sealed class ActivationService(IAppDbContext db)
{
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
