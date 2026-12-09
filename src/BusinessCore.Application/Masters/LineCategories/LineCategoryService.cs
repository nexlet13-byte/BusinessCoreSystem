using System.ComponentModel.DataAnnotations;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Lookup;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Masters.LineCategories;

public sealed class LineCategoryInput
{
    [Display(Name = "伝票")]
    [EnumDataType(typeof(SlipKind))]
    public SlipKind SlipKind { get; set; } = SlipKind.SalesOrder;

    [Display(Name = "コード")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [StringLength(10, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    [RegularExpression("^[A-Za-z0-9-]+$", ErrorMessage = "{0}は半角英数字とハイフンで入力してください。")]
    public string Code { get; set; } = string.Empty;

    [Display(Name = "区分名")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [StringLength(LineCategory.NameMaxLength, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string Name { get; set; } = string.Empty;

    [Display(Name = "扱い")]
    [EnumDataType(typeof(LineBehavior))]
    public LineBehavior Behavior { get; set; } = LineBehavior.Normal;

    public string? RowVersion { get; set; }
}

/// <summary>明細の区分マスタの管理。</summary>
public sealed class LineCategoryService(IAppDbContext db)
{
    public async Task<IReadOnlyList<LineCategory>> ListAsync(CancellationToken ct = default)
        => await db.LineCategories.AsNoTracking().OrderBy(c => c.SlipKind).ThenBy(c => c.Code).ToListAsync(ct);

    public async Task<LineCategoryInput> GetForEditAsync(int id, CancellationToken ct = default)
    {
        var c = await db.LineCategories.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw NotFoundException.For<LineCategory>(id);
        return new LineCategoryInput
        {
            SlipKind = c.SlipKind, Code = c.Code, Name = c.Name, Behavior = c.Behavior,
            RowVersion = Convert.ToBase64String(c.RowVersion),
        };
    }

    public async Task CreateAsync(LineCategoryInput input, CancellationToken ct = default)
    {
        var category = new LineCategory();
        await ApplyAsync(category, input, excludeId: null, ct);
        db.LineCategories.Add(category);
        await db.SaveChangesAsync(ct);
    }

    public async Task UpdateAsync(int id, LineCategoryInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var category = await db.LineCategories.SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw NotFoundException.For<LineCategory>(id);
        await ApplyAsync(category, input, id, ct);
        if (input.RowVersion is not null)
        {
            db.SetOriginalRowVersion(category, input.RowVersion);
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

    private async Task ApplyAsync(LineCategory category, LineCategoryInput input, int? excludeId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        var code = MasterLookupService.NormalizeCode(input.Code);
        if (await db.LineCategories.AnyAsync(c => c.SlipKind == input.SlipKind && c.Code == code && c.Id != excludeId, ct))
        {
            throw new DomainException($"コード「{code}」はすでに使われています。");
        }

        if (input.Behavior.IsReceipt() != (input.SlipKind == SlipKind.Receipt))
        {
            throw new DomainException("伝票に合う扱いを選んでください（入金の区分は「入金：」で始まる扱い）。");
        }

        if (input.Behavior.IsAdjustment() && input.SlipKind != SlipKind.Sales)
        {
            throw new DomainException("金額調整・消費税調整の扱いは、売上の区分だけで使えます。");
        }

        if (input.Behavior is LineBehavior.Return or LineBehavior.Rebate && input.SlipKind != SlipKind.Sales)
        {
            throw new DomainException("返品・割戻しの扱いは、売上の区分だけで使えます。");
        }

        category.SlipKind = input.SlipKind;
        category.Code = code;
        category.Name = input.Name.Trim();
        category.Behavior = input.Behavior;
    }
}
