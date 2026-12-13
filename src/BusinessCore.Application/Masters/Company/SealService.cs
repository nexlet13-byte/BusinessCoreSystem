using BusinessCore.Application.Abstractions;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Masters.Company;

/// <summary>印影の画像の内容。</summary>
/// <param name="Content">画像のバイト列。</param>
/// <param name="ContentType">画像の種類。</param>
public sealed record SealContent(byte[] Content, string ContentType);

/// <summary>自分の担当者印。<paramref name="EmployeeName"/> が null なら、社員に紐づいていない。</summary>
/// <param name="EmployeeName">社員の氏名（紐づいていなければ null）。</param>
/// <param name="ImageId">印影画像の Id（未登録は null）。</param>
public sealed record MySeal(string? EmployeeName, int? ImageId);

/// <summary>社印と担当者印の登録・削除・取得。差し替えた古い画像は削除する。</summary>
/// <param name="db">データベース。</param>
/// <param name="currentUser">ログイン中のユーザー。</param>
public sealed class SealService(IAppDbContext db, ICurrentUser currentUser)
{
    /// <summary>社印を登録（差し替え）する。</summary>
    /// <param name="content">画像のバイト列。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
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

    /// <summary>社印を削除する。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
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

    /// <summary>ログインユーザーの担当者印を返す。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>担当者印の状態。</returns>
    public async Task<MySeal> GetMySealAsync(CancellationToken ct = default)
        => await db.Employees.AsNoTracking()
            .Where(e => e.UserName == currentUser.UserName)
            .Select(e => new MySeal(e.Name, e.SealImageId))
            .FirstOrDefaultAsync(ct)
            ?? new MySeal(null, null);

    /// <summary>ログインユーザーの担当者印を登録（差し替え）する。</summary>
    /// <param name="content">画像のバイト列。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task SetMySealAsync(byte[] content, CancellationToken ct = default)
    {
        var employee = await db.Employees.FirstOrDefaultAsync(e => e.UserName == currentUser.UserName, ct)
            ?? throw new DomainException("社員マスタでログインユーザーを紐づけてから登録してください。");

        var oldId = employee.SealImageId;
        var image = SealImage.Create(content);
        db.SealImages.Add(image);
        await db.SaveChangesAsync(ct);

        employee.SealImageId = image.Id;
        await RemoveImageAsync(oldId, ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>ログインユーザーの担当者印を削除する。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task DeleteMySealAsync(CancellationToken ct = default)
    {
        var employee = await db.Employees.FirstOrDefaultAsync(e => e.UserName == currentUser.UserName, ct);
        if (employee?.SealImageId is not { } imageId)
        {
            return;
        }

        employee.SealImageId = null;
        await RemoveImageAsync(imageId, ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>印影の画像を返す。</summary>
    /// <param name="id">画像の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画像の内容（なければ null）。</returns>
    public Task<SealContent?> GetImageAsync(int id, CancellationToken ct = default)
        => db.SealImages.AsNoTracking()
            .Where(i => i.Id == id)
            .Select(i => new SealContent(i.Content, i.ContentType))
            .FirstOrDefaultAsync(ct);

    /// <summary>使わなくなった画像を削除の対象にする。</summary>
    /// <param name="id">画像の Id（なければ null）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task RemoveImageAsync(int? id, CancellationToken ct)
    {
        if (id is { } imageId && await db.SealImages.FirstOrDefaultAsync(i => i.Id == imageId, ct) is { } image)
        {
            db.SealImages.Remove(image);
        }
    }
}
