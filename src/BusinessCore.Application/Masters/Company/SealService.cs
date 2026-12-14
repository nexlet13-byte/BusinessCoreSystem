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

/// <summary>社印と担当者印の登録・削除・取得。</summary>
/// <param name="db">データベース。</param>
/// <param name="currentUser">ログイン中のユーザー。</param>
/// <remarks>差し替えや削除をしても、画像の行は残す。発行済みの帳票が、当時の印影で再発行できるようにするため。</remarks>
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

        var image = SealImage.Create(content);
        db.SealImages.Add(image);
        // 画像と参照の更新を1回の保存で行うため、いったん保存して Id を採番してから差し替える。
        await db.SaveChangesAsync(ct);

        company.SealImageId = image.Id;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>社印を削除する。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task DeleteCompanySealAsync(CancellationToken ct = default)
    {
        var company = await db.CompanyProfiles.OrderBy(p => p.Id).FirstOrDefaultAsync(ct);
        if (company?.SealImageId is null)
        {
            return;
        }

        company.SealImageId = null;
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

        var image = SealImage.Create(content);
        db.SealImages.Add(image);
        await db.SaveChangesAsync(ct);

        employee.SealImageId = image.Id;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>ログインユーザーの担当者印を削除する。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task DeleteMySealAsync(CancellationToken ct = default)
    {
        var employee = await db.Employees.FirstOrDefaultAsync(e => e.UserName == currentUser.UserName, ct);
        if (employee?.SealImageId is null)
        {
            return;
        }

        employee.SealImageId = null;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// 画面に表示する印影の画像を返す。返すのは、今の社印と、ログインユーザーの今の担当者印だけ
    /// （差し替えや削除の前の画像は残っているが、帳票の再発行にだけ使う）。
    /// </summary>
    /// <param name="id">画像の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画像の内容（なければ null）。</returns>
    public Task<SealContent?> GetImageAsync(int id, CancellationToken ct = default)
        => db.SealImages.AsNoTracking()
            .Where(i => i.Id == id
                && (db.CompanyProfiles.Any(c => c.SealImageId == id)
                    || db.Employees.Any(e => e.UserName == currentUser.UserName && e.SealImageId == id)))
            .Select(i => new SealContent(i.Content, i.ContentType))
            .FirstOrDefaultAsync(ct);
}
