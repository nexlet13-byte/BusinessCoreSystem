using System.ComponentModel.DataAnnotations;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Masters.Customers;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Tax;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Masters.Suppliers;

/// <summary>仕入先の登録・更新の入力。</summary>
public sealed class SupplierInput
{
    /// <summary>仕入先コード。</summary>
    [Display(Name = "仕入先コード")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [StringLength(Supplier.CodeMaxLength, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    [RegularExpression("^[A-Za-z0-9-]+$", ErrorMessage = "{0}は半角英数字とハイフンで入力してください。")]
    public string Code { get; set; } = string.Empty;

    /// <summary>仕入先名。</summary>
    [Display(Name = "仕入先名")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [StringLength(Supplier.NameMaxLength, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string Name { get; set; } = string.Empty;

    /// <summary>仕入先名のカナ。</summary>
    [Display(Name = "仕入先名カナ")]
    [StringLength(Supplier.NameMaxLength, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? NameKana { get; set; }

    /// <summary>適格請求書発行事業者の登録番号。</summary>
    [Display(Name = "登録番号")]
    public string? InvoiceRegistrationNumber { get; set; }

    /// <summary>締日（99は末日）。</summary>
    [Display(Name = "締日")]
    [ClosingDayValue]
    public int ClosingDayValue { get; set; } = ClosingDay.EndOfMonthValue;

    /// <summary>支払月（0=当月）。</summary>
    [Display(Name = "支払月")]
    [Range(0, 3, ErrorMessage = "{0}は当月〜3か月後で選択してください。")]
    public int PaymentMonthOffset { get; set; } = 1;

    /// <summary>支払日（99は末日）。</summary>
    [Display(Name = "支払日")]
    [ClosingDayValue]
    public int PaymentDayValue { get; set; } = ClosingDay.EndOfMonthValue;

    /// <summary>消費税の端数処理。</summary>
    [Display(Name = "消費税の端数処理")]
    [EnumDataType(typeof(RoundingMode))]
    public RoundingMode? TaxRounding { get; set; }

    /// <summary>画面を開いた時点の行バージョン。</summary>
    public string? RowVersion { get; set; }
}

/// <summary>仕入先一覧の1行。</summary>
/// <param name="Id">主キー。</param>
/// <param name="Code">仕入先コード。</param>
/// <param name="Name">仕入先名。</param>
/// <param name="NameKana">仕入先名のカナ。</param>
/// <param name="InvoiceRegistrationNumber">登録番号。</param>
/// <param name="IsActive">有効か。</param>
public sealed record SupplierListItem(int Id, string Code, string Name, string? NameKana, string? InvoiceRegistrationNumber, bool IsActive);

/// <summary>仕入先マスタの管理。得意先と同じく、物理削除せずに無効化する。</summary>
/// <param name="db">データベース。</param>
public sealed class SupplierService(IAppDbContext db)
{
    /// <summary>仕入先を検索する。</summary>
    /// <param name="keyword">コード・名称・カナの一部。</param>
    /// <param name="includeInactive">無効なものも含めるか。</param>
    /// <param name="page">ページ番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧の1ページ分。</returns>
    public Task<PagedResult<SupplierListItem>> SearchAsync(string? keyword, bool includeInactive, int page, CancellationToken ct = default)
    {
        var query = db.Suppliers.AsNoTracking().Where(s => includeInactive || s.IsActive);
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var k = keyword.Trim();
            query = query.Where(s => s.Code.Contains(k) || s.Name.Contains(k) || (s.NameKana != null && s.NameKana.Contains(k)));
        }

        return query
            .OrderBy(s => s.Code)
            .Select(s => new SupplierListItem(s.Id, s.Code, s.Name, s.NameKana, s.InvoiceRegistrationNumber, s.IsActive))
            .ToPagedResultAsync(page, cancellationToken: ct);
    }

    /// <summary>編集画面の入力内容を返す。</summary>
    /// <param name="id">仕入先の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>入力内容。</returns>
    public async Task<SupplierInput> GetForEditAsync(int id, CancellationToken ct = default)
    {
        var s = await db.Suppliers.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw NotFoundException.For<Supplier>(id);
        return new SupplierInput
        {
            Code = s.Code, Name = s.Name, NameKana = s.NameKana, InvoiceRegistrationNumber = s.InvoiceRegistrationNumber,
            ClosingDayValue = s.ClosingDayValue, PaymentMonthOffset = s.PaymentMonthOffset, PaymentDayValue = s.PaymentDayValue,
            TaxRounding = s.TaxRounding, RowVersion = Convert.ToBase64String(s.RowVersion),
        };
    }

    /// <summary>仕入先を登録する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>登録した Id。</returns>
    public async Task<int> CreateAsync(SupplierInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var supplier = new Supplier();
        await ApplyAsync(supplier, input, excludeId: null, ct);
        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync(ct);
        return supplier.Id;
    }

    /// <summary>仕入先を更新する。</summary>
    /// <param name="id">仕入先の Id。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task UpdateAsync(int id, SupplierInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var supplier = await db.Suppliers.SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw NotFoundException.For<Supplier>(id);
        await ApplyAsync(supplier, input, id, ct);
        if (input.RowVersion is not null)
        {
            db.SetOriginalRowVersion(supplier, input.RowVersion);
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

    /// <summary>入力内容を確かめて仕入先に反映する。</summary>
    /// <param name="supplier">反映先。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="excludeId">重複の確認から除く Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task ApplyAsync(Supplier supplier, SupplierInput input, int? excludeId, CancellationToken ct)
    {
        var code = input.Code.Trim().ToUpperInvariant();
        if (await db.Suppliers.AnyAsync(s => s.Code == code && s.Id != excludeId, ct))
        {
            throw new DomainException($"仕入先コード「{code}」はすでに使われています。");
        }

        string? registration = null;
        if (!string.IsNullOrWhiteSpace(input.InvoiceRegistrationNumber))
        {
            registration = InvoiceRegistrationNumber.Normalize(input.InvoiceRegistrationNumber);
            if (!InvoiceRegistrationNumber.HasValidFormat(registration))
            {
                throw new DomainException("登録番号は「T」＋13桁の数字で入力してください。");
            }

            if (!InvoiceRegistrationNumber.IsValid(registration))
            {
                throw new DomainException("登録番号の検査用数字（T の次の1桁）が合いません。番号を確かめてください。");
            }
        }

        supplier.Code = code;
        supplier.Name = input.Name.Trim();
        supplier.NameKana = string.IsNullOrWhiteSpace(input.NameKana) ? null : input.NameKana.Trim();
        supplier.InvoiceRegistrationNumber = registration;
        supplier.ClosingDayValue = input.ClosingDayValue;
        supplier.PaymentMonthOffset = input.PaymentMonthOffset;
        supplier.PaymentDayValue = input.PaymentDayValue;
        supplier.TaxRounding = input.TaxRounding;
        supplier.NormalizeTerms();
    }
}
