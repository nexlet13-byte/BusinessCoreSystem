using System.ComponentModel.DataAnnotations;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Lookup;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Masters.BankAccounts;

/// <summary>自社の銀行口座の登録・更新の入力。</summary>
public sealed class BankAccountInput
{
    /// <summary>口座コード。</summary>
    [Display(Name = "口座コード")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [StringLength(BankAccount.CodeMaxLength, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    [RegularExpression("^[A-Za-z0-9-]+$", ErrorMessage = "{0}は半角英数字とハイフンで入力してください。")]
    public string Code { get; set; } = string.Empty;

    /// <summary>銀行（支店）の Id。</summary>
    [Display(Name = "銀行（支店）")]
    [Required(ErrorMessage = "{0}を選択してください。")]
    public int? BankBranchId { get; set; }

    /// <summary>預金の種別。</summary>
    [Display(Name = "預金の種別")]
    [Required(ErrorMessage = "{0}を選択してください。")]
    public DepositType? DepositType { get; set; }

    /// <summary>口座番号。</summary>
    [Display(Name = "口座番号")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [RegularExpression(@"^\d{1,7}$", ErrorMessage = "{0}は半角の数字7桁以内で入力してください。")]
    public string AccountNumber { get; set; } = string.Empty;

    /// <summary>口座名義。</summary>
    [Display(Name = "口座名義")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [StringLength(BankAccount.HolderNameMaxLength, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string HolderName { get; set; } = string.Empty;

    /// <summary>画面を開いた時点の行バージョン。</summary>
    public string? RowVersion { get; set; }
}

/// <summary>自社の銀行口座一覧の1行。</summary>
/// <param name="Id">主キー。</param>
/// <param name="Code">口座コード。</param>
/// <param name="BankName">銀行名。</param>
/// <param name="BranchName">支店名。</param>
/// <param name="DepositType">預金の種別。</param>
/// <param name="AccountNumber">口座番号。</param>
/// <param name="HolderName">口座名義。</param>
/// <param name="IsActive">有効か。</param>
public sealed record BankAccountListItem(
    int Id, string Code, string BankName, string BranchName, DepositType DepositType, string AccountNumber, string HolderName, bool IsActive);

/// <summary>口座の登録画面で選ぶ、銀行（支店）の選択肢。</summary>
/// <param name="Id">銀行（支店）の Id。</param>
/// <param name="Label">表示する文字（銀行コード 銀行名 支店コード 支店名）。</param>
public sealed record BankBranchOption(int Id, string Label);

/// <summary>自社の銀行口座マスタの管理。</summary>
/// <param name="db">データベース。</param>
public sealed class BankAccountService(IAppDbContext db)
{
    /// <summary>口座を検索する。</summary>
    /// <param name="keyword">口座コード・銀行名・支店名・口座番号・口座名義の一部。</param>
    /// <param name="includeInactive">無効なものも含めるか。</param>
    /// <param name="page">ページ番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧の1ページ分。</returns>
    public Task<PagedResult<BankAccountListItem>> SearchAsync(string? keyword, bool includeInactive, int page, CancellationToken ct = default)
    {
        var accounts = db.BankAccounts.AsNoTracking().Where(a => includeInactive || a.IsActive);
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var k = keyword.Trim();
            var code = MasterLookupService.NormalizeCode(keyword);
            accounts = accounts.Where(a => a.Code.Contains(code) || a.AccountNumber.Contains(code) || a.HolderName.Contains(k)
                || db.BankBranches.Any(b => b.Id == a.BankBranchId && (b.BankName.Contains(k) || b.BranchName.Contains(k))));
        }

        return (
            from a in accounts
            join b in db.BankBranches.AsNoTracking() on a.BankBranchId equals b.Id
            orderby a.Code
            select new BankAccountListItem(a.Id, a.Code, b.BankName, b.BranchName, a.DepositType, a.AccountNumber, a.HolderName, a.IsActive))
            .ToPagedResultAsync(page, cancellationToken: ct);
    }

    /// <summary>口座の登録画面で選べる銀行（支店）を返す。有効なものと、いま選んでいるもの。</summary>
    /// <param name="selectedId">いま選んでいる銀行（支店）の Id（なければ null）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>選択肢。</returns>
    public async Task<IReadOnlyList<BankBranchOption>> BranchOptionsAsync(int? selectedId, CancellationToken ct = default)
        => await db.BankBranches.AsNoTracking()
            .Where(b => b.IsActive || b.Id == selectedId)
            .OrderBy(b => b.BankCode).ThenBy(b => b.BranchCode)
            .Select(b => new BankBranchOption(b.Id, b.BankCode + " " + b.BankName + " " + b.BranchCode + " " + b.BranchName))
            .ToListAsync(ct);

    /// <summary>編集画面の入力内容を返す。</summary>
    /// <param name="id">口座の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>入力内容。</returns>
    public async Task<BankAccountInput> GetForEditAsync(int id, CancellationToken ct = default)
    {
        var a = await db.BankAccounts.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw NotFoundException.For<BankAccount>(id);
        return new BankAccountInput
        {
            Code = a.Code, BankBranchId = a.BankBranchId, DepositType = a.DepositType, AccountNumber = a.AccountNumber,
            HolderName = a.HolderName, RowVersion = Convert.ToBase64String(a.RowVersion),
        };
    }

    /// <summary>口座を登録する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>登録した Id。</returns>
    public async Task<int> CreateAsync(BankAccountInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!await db.BankBranches.AnyAsync(b => b.Id == input.BankBranchId && b.IsActive, ct))
        {
            throw new DomainException("選択した銀行（支店）は使えません。");
        }

        var account = new BankAccount();
        await ApplyAsync(account, input, excludeId: null, ct);
        db.BankAccounts.Add(account);
        await db.SaveChangesAsync(ct);
        return account.Id;
    }

    /// <summary>口座を更新する。</summary>
    /// <param name="id">口座の Id。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task UpdateAsync(int id, BankAccountInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var account = await db.BankAccounts.SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw NotFoundException.For<BankAccount>(id);
        if (input.BankBranchId != account.BankBranchId
            && !await db.BankBranches.AnyAsync(b => b.Id == input.BankBranchId && b.IsActive, ct))
        {
            throw new DomainException("選択した銀行（支店）は使えません。");
        }

        // 入金に使った口座は、科目（普通・当座）や振込先が過去の入金と食い違わないよう、口座そのものは変えられない。
        var identityChanged = input.BankBranchId != account.BankBranchId || input.DepositType != account.DepositType
            || MasterLookupService.NormalizeCode(input.AccountNumber) != account.AccountNumber;
        if (identityChanged && await db.Receipts.AnyAsync(r => r.Lines.Any(l => l.BankAccountId == id), ct))
        {
            throw new DomainException("入金に使った口座は、銀行（支店）・預金の種別・口座番号を変えられません。口座コードと名義は変更できます。");
        }

        await ApplyAsync(account, input, id, ct);
        if (input.RowVersion is not null)
        {
            db.SetOriginalRowVersion(account, input.RowVersion);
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

    /// <summary>入力内容を確かめて口座に反映する。</summary>
    /// <param name="account">反映先。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="excludeId">重複の確認から除く Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task ApplyAsync(BankAccount account, BankAccountInput input, int? excludeId, CancellationToken ct)
    {
        var code = MasterLookupService.NormalizeCode(input.Code);
        var branchId = input.BankBranchId!.Value;
        var depositType = input.DepositType!.Value;
        var number = MasterLookupService.NormalizeCode(input.AccountNumber);

        if (await db.BankAccounts.AnyAsync(a => a.Code == code && a.Id != excludeId, ct))
        {
            throw new DomainException($"口座コード「{code}」はすでに使われています。");
        }

        if (await db.BankAccounts.AnyAsync(
            a => a.BankBranchId == branchId && a.DepositType == depositType && a.AccountNumber == number && a.Id != excludeId, ct))
        {
            throw new DomainException("同じ銀行（支店）・預金の種別・口座番号の口座がすでに登録されています。");
        }

        account.Code = code;
        account.BankBranchId = branchId;
        account.DepositType = depositType;
        account.AccountNumber = number;
        account.HolderName = input.HolderName.Trim();
    }
}
