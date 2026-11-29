using BusinessCore.Application.Abstractions;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Masters.Company;

public sealed record SealContent(byte[] Content, string ContentType);

/// <summary>社印と担当者印の登録・削除・取得。差し替えた古い画像は削除する。</summary>
public sealed class SealService(IAppDbContext db, ICurrentUser currentUser)
{
    public async Task SetCompanySealAsync(byte[] content, CancellationToken ct = default)
    {
        var company = await db.CompanyProfiles.OrderBy(p => p.Id).FirstOrDefaultAsync(ct)
            ?? throw new DomainException("先に会社の情報を登録してください。");

        var oldId = company.SealImageId;
        var image = SealImage.Create(content);
        db.SealImages.Add(image);
        // 画像と参照の更新を1回の保存で行うため、いったん保存して Id を採番してから差し替える。
        await db.SaveChangesAsync(ct);

        company.SealImageId = image.Id;
        await RemoveImageAsync(oldId, ct);
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteCompanySealAsync(CancellationToken ct = default)
    {
        var company = await db.CompanyProfiles.OrderBy(p => p.Id).FirstOrDefaultAsync(ct);
        if (company?.SealImageId is not { } imageId)
        {
            return;
        }

        company.SealImageId = null;
        await RemoveImageAsync(imageId, ct);
        await db.SaveChangesAsync(ct);
    }

    public Task<int?> GetMySealImageIdAsync(CancellationToken ct = default)
        => db.StaffSeals.AsNoTracking()
            .Where(s => s.UserName == currentUser.UserName)
            .Select(s => (int?)s.SealImageId)
            .FirstOrDefaultAsync(ct);

    public async Task SetMySealAsync(byte[] content, CancellationToken ct = default)
    {
        var image = SealImage.Create(content);
        db.SealImages.Add(image);
        await db.SaveChangesAsync(ct);

        var seal = await db.StaffSeals.FirstOrDefaultAsync(s => s.UserName == currentUser.UserName, ct);
        if (seal is null)
        {
            db.StaffSeals.Add(new StaffSeal { UserName = currentUser.UserName, SealImageId = image.Id });
        }
        else
        {
            await RemoveImageAsync(seal.SealImageId, ct);
            seal.SealImageId = image.Id;
        }

        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteMySealAsync(CancellationToken ct = default)
    {
        var seal = await db.StaffSeals.FirstOrDefaultAsync(s => s.UserName == currentUser.UserName, ct);
        if (seal is null)
        {
            return;
        }

        db.StaffSeals.Remove(seal);
        await RemoveImageAsync(seal.SealImageId, ct);
        await db.SaveChangesAsync(ct);
    }

    public Task<SealContent?> GetImageAsync(int id, CancellationToken ct = default)
        => db.SealImages.AsNoTracking()
            .Where(i => i.Id == id)
            .Select(i => new SealContent(i.Content, i.ContentType))
            .FirstOrDefaultAsync(ct);

    private async Task RemoveImageAsync(int? id, CancellationToken ct)
    {
        if (id is { } imageId && await db.SealImages.FirstOrDefaultAsync(i => i.Id == imageId, ct) is { } image)
        {
            db.SealImages.Remove(image);
        }
    }
}
