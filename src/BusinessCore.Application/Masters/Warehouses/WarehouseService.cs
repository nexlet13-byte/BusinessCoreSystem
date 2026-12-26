using System.ComponentModel.DataAnnotations;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Masters.Warehouses;

/// <summary>倉庫の登録・更新の入力。</summary>
public sealed class WarehouseInput
{
    /// <summary>倉庫コード。</summary>
    [Display(Name = "倉庫コード")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [StringLength(Warehouse.CodeMaxLength, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    [RegularExpression("^[A-Za-z0-9-]+$", ErrorMessage = "{0}は半角英数字とハイフンで入力してください。")]
    public string Code { get; set; } = string.Empty;

    /// <summary>倉庫名。</summary>
    [Display(Name = "倉庫名")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [StringLength(Warehouse.NameMaxLength, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string Name { get; set; } = string.Empty;

    /// <summary>画面を開いた時点の行バージョン。</summary>
    public string? RowVersion { get; set; }
}

/// <summary>倉庫一覧の1行。</summary>
/// <param name="Id">主キー。</param>
/// <param name="Code">倉庫コード。</param>
/// <param name="Name">倉庫名。</param>
/// <param name="IsActive">有効か。</param>
/// <param name="IsDefault">会社の既定の倉庫か。</param>
public sealed record WarehouseListItem(int Id, string Code, string Name, bool IsActive, bool IsDefault);

/// <summary>倉庫マスタの管理。物理削除せずに無効化する。</summary>
/// <param name="db">データベース。</param>
public sealed class WarehouseService(IAppDbContext db)
{
    /// <summary>倉庫を検索する。</summary>
    /// <param name="keyword">コード・名称の一部。</param>
    /// <param name="includeInactive">無効なものも含めるか。</param>
    /// <param name="page">ページ番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧の1ページ分。</returns>
    public Task<PagedResult<WarehouseListItem>> SearchAsync(string? keyword, bool includeInactive, int page, CancellationToken ct = default)
    {
        var query = db.Warehouses.AsNoTracking().Where(w => includeInactive || w.IsActive);
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var k = keyword.Trim();
            query = query.Where(w => w.Code.Contains(k) || w.Name.Contains(k));
        }

        var defaultId = db.CompanyProfiles.Select(c => c.DefaultWarehouseId).FirstOrDefault();
        return query
            .OrderBy(w => w.Code)
            .Select(w => new WarehouseListItem(w.Id, w.Code, w.Name, w.IsActive, w.Id == defaultId))
            .ToPagedResultAsync(page, cancellationToken: ct);
    }

    /// <summary>編集画面の入力内容を返す。</summary>
    /// <param name="id">倉庫の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>入力内容。</returns>
    public async Task<WarehouseInput> GetForEditAsync(int id, CancellationToken ct = default)
    {
        var w = await db.Warehouses.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw NotFoundException.For<Warehouse>(id);
        return new WarehouseInput { Code = w.Code, Name = w.Name, RowVersion = Convert.ToBase64String(w.RowVersion) };
    }

    /// <summary>倉庫を登録する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>登録した Id。</returns>
    public async Task<int> CreateAsync(WarehouseInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var warehouse = new Warehouse();
        await ApplyAsync(warehouse, input, excludeId: null, ct);
        db.Warehouses.Add(warehouse);
        await db.SaveChangesAsync(ct);
        return warehouse.Id;
    }

    /// <summary>倉庫を更新する。</summary>
    /// <param name="id">倉庫の Id。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task UpdateAsync(int id, WarehouseInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var warehouse = await db.Warehouses.SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw NotFoundException.For<Warehouse>(id);
        await ApplyAsync(warehouse, input, id, ct);
        if (input.RowVersion is not null)
        {
            db.SetOriginalRowVersion(warehouse, input.RowVersion);
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyException("他のユーザーが先に更新しました。画面を開き直してから、もう一度操作してください。", ex);
        }
    }

    /// <summary>入力内容を確かめて倉庫に反映する。</summary>
    /// <param name="warehouse">反映先。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="excludeId">重複の確認から除く Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task ApplyAsync(Warehouse warehouse, WarehouseInput input, int? excludeId, CancellationToken ct)
    {
        var code = input.Code.Trim().ToUpperInvariant();
        if (await db.Warehouses.AnyAsync(w => w.Code == code && w.Id != excludeId, ct))
        {
            throw new DomainException($"倉庫コード「{code}」はすでに使われています。");
        }

        warehouse.Code = code;
        warehouse.Name = input.Name.Trim();
    }
}
