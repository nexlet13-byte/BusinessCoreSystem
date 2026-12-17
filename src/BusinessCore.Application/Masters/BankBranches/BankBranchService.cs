using System.ComponentModel.DataAnnotations;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Lookup;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Masters.BankBranches;

/// <summary>銀行（支店）の登録・更新の入力。</summary>
public sealed class BankBranchInput
{
    /// <summary>銀行コード。</summary>
    [Display(Name = "銀行コード")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [RegularExpression(@"^\d{4}$", ErrorMessage = "{0}は半角の数字4桁で入力してください。")]
    public string BankCode { get; set; } = string.Empty;

    /// <summary>銀行名。</summary>
    [Display(Name = "銀行名")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [StringLength(BankBranch.NameMaxLength, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string BankName { get; set; } = string.Empty;

    /// <summary>支店コード。</summary>
    [Display(Name = "支店コード")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [RegularExpression(@"^\d{3}$", ErrorMessage = "{0}は半角の数字3桁で入力してください。")]
    public string BranchCode { get; set; } = string.Empty;

    /// <summary>支店名。</summary>
    [Display(Name = "支店名")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [StringLength(BankBranch.NameMaxLength, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string BranchName { get; set; } = string.Empty;

    /// <summary>画面を開いた時点の行バージョン。</summary>
    public string? RowVersion { get; set; }
}

/// <summary>銀行（支店）一覧の1行。</summary>
/// <param name="Id">主キー。</param>
/// <param name="BankCode">銀行コード。</param>
/// <param name="BankName">銀行名。</param>
/// <param name="BranchCode">支店コード。</param>
/// <param name="BranchName">支店名。</param>
/// <param name="IsActive">有効か。</param>
public sealed record BankBranchListItem(int Id, string BankCode, string BankName, string BranchCode, string BranchName, bool IsActive);

/// <summary>銀行（支店）マスタの管理。</summary>
/// <param name="db">データベース。</param>
public sealed class BankBranchService(IAppDbContext db)
{
    /// <summary>銀行（支店）を検索する。</summary>
    /// <param name="keyword">銀行コード・銀行名・支店コード・支店名の一部。</param>
    /// <param name="includeInactive">無効なものも含めるか。</param>
    /// <param name="page">ページ番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧の1ページ分。</returns>
    public Task<PagedResult<BankBranchListItem>> SearchAsync(string? keyword, bool includeInactive, int page, CancellationToken ct = default)
    {
        var branches = db.BankBranches.AsNoTracking().Where(b => includeInactive || b.IsActive);
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var k = keyword.Trim();
            var code = MasterLookupService.NormalizeCode(keyword);
            branches = branches.Where(b => b.BankCode.Contains(code) || b.BranchCode.Contains(code) || b.BankName.Contains(k) || b.BranchName.Contains(k));
        }

        return branches
            .OrderBy(b => b.BankCode).ThenBy(b => b.BranchCode)
            .Select(b => new BankBranchListItem(b.Id, b.BankCode, b.BankName, b.BranchCode, b.BranchName, b.IsActive))
            .ToPagedResultAsync(page, cancellationToken: ct);
    }

    /// <summary>編集画面の入力内容を返す。</summary>
    /// <param name="id">銀行（支店）の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>入力内容。</returns>
    public async Task<BankBranchInput> GetForEditAsync(int id, CancellationToken ct = default)
    {
        var b = await db.BankBranches.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw NotFoundException.For<BankBranch>(id);
        return new BankBranchInput
        {
            BankCode = b.BankCode, BankName = b.BankName, BranchCode = b.BranchCode, BranchName = b.BranchName,
            RowVersion = Convert.ToBase64String(b.RowVersion),
        };
    }

    /// <summary>銀行（支店）を登録する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>登録した Id。</returns>
    public async Task<int> CreateAsync(BankBranchInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var branch = new BankBranch();
        await ApplyAsync(branch, input, excludeId: null, ct);
        db.BankBranches.Add(branch);
        await db.SaveChangesAsync(ct);
        return branch.Id;
    }

    /// <summary>銀行（支店）を更新する。銀行名を変えると、同じ銀行コードの支店の銀行名もそろえて変える。</summary>
    /// <param name="id">銀行（支店）の Id。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task UpdateAsync(int id, BankBranchInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var branch = await db.BankBranches.SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw NotFoundException.For<BankBranch>(id);
        if (MasterLookupService.NormalizeCode(input.BankCode) != branch.BankCode)
        {
            // 口座が参照している支店の銀行を、あとから別の銀行にすると、口座の内容が変わってしまう。
            throw new DomainException("銀行コードは変更できません。新しい銀行（支店）を登録してください。");
        }

        await ApplyAsync(branch, input, id, ct);
        if (input.RowVersion is not null)
        {
            db.SetOriginalRowVersion(branch, input.RowVersion);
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

    /// <summary>入力内容を確かめて銀行（支店）に反映する。</summary>
    /// <param name="branch">反映先。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="excludeId">重複の確認から除く Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task ApplyAsync(BankBranch branch, BankBranchInput input, int? excludeId, CancellationToken ct)
    {
        var bankCode = MasterLookupService.NormalizeCode(input.BankCode);
        var branchCode = MasterLookupService.NormalizeCode(input.BranchCode);
        if (await db.BankBranches.AnyAsync(b => b.BankCode == bankCode && b.BranchCode == branchCode && b.Id != excludeId, ct))
        {
            throw new DomainException($"銀行コード「{bankCode}」の支店コード「{branchCode}」はすでに登録されています。");
        }

        var bankName = input.BankName.Trim();
        var siblings = await db.BankBranches.Where(b => b.BankCode == bankCode && b.Id != excludeId).ToListAsync(ct);
        if (excludeId is null && siblings.Count > 0 && siblings.Any(b => b.BankName != bankName))
        {
            // 同じ銀行は、どの支店でも同じ銀行名にする（違う名前にしたいときは、既存の支店で銀行名を変える）。
            throw new DomainException($"銀行コード「{bankCode}」の銀行名は「{siblings[0].BankName}」で登録されています。");
        }

        branch.BankCode = bankCode;
        branch.BankName = bankName;
        branch.BranchCode = branchCode;
        branch.BranchName = input.BranchName.Trim();

        // 銀行名を変えたときは、同じ銀行の支店もそろえて変える。
        if (excludeId is not null)
        {
            foreach (var sibling in siblings)
            {
                sibling.BankName = bankName;
            }
        }
    }
}
