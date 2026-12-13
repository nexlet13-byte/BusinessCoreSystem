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
    /// <summary>コード。</summary>
    [Display(Name = "コード")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [StringLength(10, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    [RegularExpression("^[A-Za-z0-9-]+$", ErrorMessage = "{0}は半角英数字とハイフンで入力してください。")]
    public string Code { get; set; } = string.Empty;

    /// <summary>名称。</summary>
    [Display(Name = "名称")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [StringLength(50, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string Name { get; set; } = string.Empty;

    /// <summary>画面を開いた時点の行バージョン。</summary>
    public string? RowVersion { get; set; }
}

/// <summary>コードマスタ一覧の1行。</summary>
/// <param name="Id">主キー。</param>
/// <param name="Code">コード。</param>
/// <param name="Name">名称。</param>
/// <param name="IsActive">有効か。</param>
public sealed record CodeMasterListItem(int Id, string Code, string Name, bool IsActive);

/// <summary>コードと名称のマスタの管理。ほかのマスタと同じく、物理削除せずに無効化する。</summary>
/// <typeparam name="T">マスタの型。</typeparam>
/// <param name="db">データベース。</param>
public sealed class CodeMasterService<T>(IAppDbContext db)
    where T : CodeMaster, new()
{
    /// <summary>一覧を検索する。</summary>
    /// <param name="keyword">コードか名称の一部。</param>
    /// <param name="includeInactive">無効なものも含めるか。</param>
    /// <param name="page">ページ番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧の1ページ分。</returns>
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

    /// <summary>編集画面の入力内容を返す。</summary>
    /// <param name="id">マスタの Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>入力内容。</returns>
    public async Task<CodeMasterInput> GetForEditAsync(int id, CancellationToken ct = default)
    {
        var item = await db.CodeMasters<T>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw NotFoundException.For<T>(id);
        return new CodeMasterInput
        {
            Code = item.Code, Name = item.Name, RowVersion = Convert.ToBase64String(item.RowVersion),
        };
    }

    /// <summary>マスタを登録する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="nameMaxLength">名称の最大文字数。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>登録した Id。</returns>
    public async Task<int> CreateAsync(CodeMasterInput input, int nameMaxLength, CancellationToken ct = default)
    {
        var item = new T();
        await ApplyAsync(item, input, nameMaxLength, excludeId: null, ct);
        db.CodeMasters<T>().Add(item);
        await db.SaveChangesAsync(ct);
        return item.Id;
    }

    /// <summary>マスタを更新する。</summary>
    /// <param name="id">マスタの Id。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="nameMaxLength">名称の最大文字数。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task UpdateAsync(int id, CodeMasterInput input, int nameMaxLength, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var item = await db.CodeMasters<T>().SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw NotFoundException.For<T>(id);
        await ApplyAsync(item, input, nameMaxLength, id, ct);
        if (input.RowVersion is not null)
        {
            db.SetOriginalRowVersion(item, input.RowVersion);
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

    /// <summary>入力内容を確かめてマスタに反映する。</summary>
    /// <param name="item">反映先。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="nameMaxLength">名称の最大文字数。</param>
    /// <param name="excludeId">重複の確認から除く Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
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
    }
}
