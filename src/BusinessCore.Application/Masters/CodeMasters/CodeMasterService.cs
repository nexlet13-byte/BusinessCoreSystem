using System.ComponentModel.DataAnnotations;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Lookup;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Masters.CodeMasters;

/// <summary>コードと名称のマスタの登録・更新の入力。</summary>
public sealed class CodeMasterInput
{
    [Display(Name = "コード")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [StringLength(10, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    [RegularExpression("^[A-Za-z0-9-]+$", ErrorMessage = "{0}は半角英数字とハイフンで入力してください。")]
    public string Code { get; set; } = string.Empty;

    [Display(Name = "名称")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [StringLength(50, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string Name { get; set; } = string.Empty;

    [Display(Name = "有効")]
    public bool IsActive { get; set; } = true;

    public string? RowVersion { get; set; }
}

public sealed record CodeMasterListItem(int Id, string Code, string Name, bool IsActive);

/// <summary>コードと名称のマスタの管理。ほかのマスタと同じく、物理削除せずに無効化する。</summary>
public sealed class CodeMasterService<T>(IAppDbContext db)
    where T : CodeMaster, new()
{
    public Task<PagedResult<CodeMasterListItem>> SearchAsync(
        string? keyword, bool includeInactive, int page, CancellationToken ct = default)
    {
        var query = db.CodeMasters<T>().AsNoTracking().Where(x => includeInactive || x.IsActive);
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var k = keyword.Trim();
            var code = MasterLookupService.NormalizeCode(keyword);
            query = query.Where(x => x.Code.Contains(code) || x.Name.Contains(k));
        }

        return query.OrderBy(x => x.Code)
            .Select(x => new CodeMasterListItem(x.Id, x.Code, x.Name, x.IsActive))
            .ToPagedResultAsync(page, cancellationToken: ct);
    }

    public async Task<CodeMasterInput> GetForEditAsync(int id, CancellationToken ct = default)
    {
        var item = await db.CodeMasters<T>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw NotFoundException.For<T>(id);
        return new CodeMasterInput
        {
            Code = item.Code, Name = item.Name, IsActive = item.IsActive, RowVersion = Convert.ToBase64String(item.RowVersion),
        };
    }

    public async Task<int> CreateAsync(CodeMasterInput input, int nameMaxLength, CancellationToken ct = default)
    {
        var item = new T();
        await ApplyAsync(item, input, nameMaxLength, excludeId: null, ct);
        db.CodeMasters<T>().Add(item);
        await db.SaveChangesAsync(ct);
        return item.Id;
    }

    public async Task UpdateAsync(int id, CodeMasterInput input, int nameMaxLength, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var item = await db.CodeMasters<T>().SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw NotFoundException.For<T>(id);
        await ApplyAsync(item, input, nameMaxLength, id, ct);
        if (input.RowVersion is not null)
        {
            db.SetOriginalRowVersion(item, Convert.FromBase64String(input.RowVersion));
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

    private async Task ApplyAsync(T item, CodeMasterInput input, int nameMaxLength, int? excludeId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        var code = MasterLookupService.NormalizeCode(input.Code);
        var name = input.Name.Trim();
        if (name.Length > nameMaxLength)
        {
            throw new DomainException($"名称は{nameMaxLength}文字以内で入力してください。");
        }

        if (await db.CodeMasters<T>().AnyAsync(x => x.Code == code && x.Id != excludeId, ct))
        {
            throw new DomainException($"コード「{code}」はすでに使われています。");
        }

        item.Code = code;
        item.Name = name;
        item.IsActive = input.IsActive;
    }
}
