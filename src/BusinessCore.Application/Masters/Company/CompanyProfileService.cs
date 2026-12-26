using System.ComponentModel.DataAnnotations;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Tax;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Masters.Company;

/// <summary>自社情報の入力。適格請求書の発行者欄に印字される。</summary>
public sealed class CompanyProfileInput
{
    /// <summary>会社名。</summary>
    [Display(Name = "会社名")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [StringLength(100, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string Name { get; set; } = string.Empty;

    /// <summary>会社名のカナ。</summary>
    [Display(Name = "会社名カナ")]
    [StringLength(100, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? NameKana { get; set; }

    /// <summary>代表者の役職。</summary>
    [Display(Name = "代表者の役職")]
    [StringLength(30, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? RepresentativeTitle { get; set; }

    /// <summary>代表者の氏名。</summary>
    [Display(Name = "代表者名")]
    [StringLength(50, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? RepresentativeName { get; set; }

    /// <summary>適格請求書発行事業者の登録番号。</summary>
    [Display(Name = "登録番号")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [StringLength(20)]
    public string InvoiceRegistrationNumber { get; set; } = string.Empty;

    /// <summary>郵便番号。</summary>
    [Display(Name = "郵便番号")]
    [RegularExpression(@"^\d{3}-?\d{4}$", ErrorMessage = "{0}は 123-4567 の形式で入力してください。")]
    public string? PostalCode { get; set; }

    /// <summary>住所。</summary>
    [Display(Name = "住所")]
    [StringLength(200, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? Address { get; set; }

    /// <summary>住所の2行目（建物名など）。</summary>
    [Display(Name = "住所2（建物名など）")]
    [StringLength(100, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? Address2 { get; set; }

    /// <summary>FAX番号。</summary>
    [Display(Name = "FAX番号")]
    [StringLength(20, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? Fax { get; set; }

    /// <summary>メールアドレス。</summary>
    [Display(Name = "メールアドレス")]
    [EmailAddress(ErrorMessage = "{0}の形式が正しくありません。")]
    [StringLength(100, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? Email { get; set; }

    /// <summary>入金予定日が休日の場合の扱い。</summary>
    [Display(Name = "入金日が休日の場合")]
    [EnumDataType(typeof(HolidayAdjustment))]
    public HolidayAdjustment HolidayAdjustment { get; set; } = HolidayAdjustment.Next;

    /// <summary>決算月。</summary>
    [Display(Name = "決算月")]
    [Range(1, 12, ErrorMessage = "{0}を選択してください。")]
    public int FiscalClosingMonth { get; set; } = 3;

    /// <summary>既定の倉庫（倉庫マスタの Id）。</summary>
    [Display(Name = "既定の倉庫")]
    public int? DefaultWarehouseId { get; set; }

    /// <summary>帳票の印影欄の形式。</summary>
    [Display(Name = "帳票の印影")]
    [EnumDataType(typeof(ReportSealLayout))]
    public ReportSealLayout SealLayout { get; set; } = ReportSealLayout.CompanySealOnly;

    /// <summary>登録済みの社印（表示用）。</summary>
    public int? SealImageId { get; set; }

    /// <summary>電話番号。</summary>
    [Display(Name = "電話番号")]
    [StringLength(20, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? Phone { get; set; }

    /// <summary>振込先。</summary>
    [Display(Name = "振込先")]
    [StringLength(200, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? BankAccount { get; set; }

    /// <summary>消費税の端数処理。</summary>
    [Display(Name = "消費税の端数処理")]
    [EnumDataType(typeof(RoundingMode))]
    public RoundingMode TaxRounding { get; set; } = RoundingMode.Floor;

    /// <summary>消費税の計算単位。</summary>
    [Display(Name = "消費税の計算単位")]
    [EnumDataType(typeof(TaxCalculationUnit))]
    public TaxCalculationUnit TaxCalculationUnit { get; set; } = TaxCalculationUnit.Invoice;

    /// <summary>金額の端数処理。</summary>
    [Display(Name = "金額の端数処理")]
    [EnumDataType(typeof(RoundingMode))]
    public RoundingMode AmountRounding { get; set; } = RoundingMode.Floor;

    /// <summary>画面を開いた時点の行バージョン。</summary>
    public string? RowVersion { get; set; }
}

/// <summary>自社情報の照会と更新。</summary>
/// <param name="db">データベース。</param>
public sealed class CompanyProfileService(IAppDbContext db)
{
    /// <summary>編集画面の入力内容を返す（未登録なら空の内容）。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>入力内容。</returns>
    public async Task<CompanyProfileInput> GetForEditAsync(CancellationToken ct = default)
    {
        var p = await db.CompanyProfiles.AsNoTracking().OrderBy(x => x.Id).FirstOrDefaultAsync(ct);
        if (p is null)
        {
            return new CompanyProfileInput();
        }

        return new CompanyProfileInput
        {
            Name = p.Name,
            NameKana = p.NameKana,
            RepresentativeTitle = p.RepresentativeTitle,
            RepresentativeName = p.RepresentativeName,
            Address2 = p.Address2,
            Fax = p.Fax,
            Email = p.Email,
            HolidayAdjustment = p.HolidayAdjustment,
            FiscalClosingMonth = p.FiscalClosingMonth,
            DefaultWarehouseId = p.DefaultWarehouseId,
            SealLayout = p.SealLayout,
            SealImageId = p.SealImageId,
            InvoiceRegistrationNumber = p.InvoiceRegistrationNumber,
            PostalCode = p.PostalCode,
            Address = p.Address,
            Phone = p.Phone,
            BankAccount = p.BankAccount,
            TaxRounding = p.TaxRounding,
            TaxCalculationUnit = p.TaxCalculationUnit,
            AmountRounding = p.AmountRounding,
            RowVersion = Convert.ToBase64String(p.RowVersion),
        };
    }

    /// <summary>既定の倉庫に選べる倉庫（有効なものと、いま設定されているもの）を返す。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>倉庫の Id と「コード 名称」。</returns>
    public async Task<List<(int Id, string Label)>> WarehouseOptionsAsync(CancellationToken ct = default)
    {
        var current = await db.CompanyProfiles.Select(c => c.DefaultWarehouseId).FirstOrDefaultAsync(ct);
        var rows = await db.Warehouses.AsNoTracking()
            .Where(w => w.IsActive || w.Id == current).OrderBy(w => w.Code)
            .Select(w => new { w.Id, w.Code, w.Name }).ToListAsync(ct);
        return rows.Select(w => (w.Id, $"{w.Code} {w.Name}")).ToList();
    }

    /// <summary>自社情報を登録または更新する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task UpdateAsync(CompanyProfileInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        var registrationNumber = InvoiceRegistrationNumber.Normalize(input.InvoiceRegistrationNumber);
        if (!InvoiceRegistrationNumber.HasValidFormat(registrationNumber))
        {
            throw new DomainException("登録番号は「T」＋13桁の数字で入力してください。");
        }

        if (!InvoiceRegistrationNumber.IsValid(registrationNumber))
        {
            throw new DomainException("登録番号の検査用数字（T の次の1桁）が合いません。番号を確かめてください。");
        }

        var profile = await db.CompanyProfiles.OrderBy(x => x.Id).FirstOrDefaultAsync(ct);
        if (profile is null)
        {
            profile = new CompanyProfile();
            db.CompanyProfiles.Add(profile);
        }
        else if (input.RowVersion is not null)
        {
            db.SetOriginalRowVersion(profile, input.RowVersion);
        }

        if (profile.Id != 0 && profile.FiscalClosingMonth != input.FiscalClosingMonth && await db.JournalEntries.AnyAsync(ct))
        {
            throw new DomainException("仕訳が登録されているため、決算月は変更できません（会計年度の区切りが変わり、残高や元帳に影響するため）。");
        }

        profile.Name = input.Name.Trim();
        profile.NameKana = input.NameKana?.Trim();
        profile.RepresentativeTitle = input.RepresentativeTitle?.Trim();
        profile.RepresentativeName = input.RepresentativeName?.Trim();
        profile.Address2 = input.Address2?.Trim();
        profile.Fax = input.Fax?.Trim();
        profile.Email = input.Email?.Trim();
        profile.HolidayAdjustment = input.HolidayAdjustment;
        profile.FiscalClosingMonth = input.FiscalClosingMonth;
        if (input.DefaultWarehouseId is { } warehouseId
            && !await db.Warehouses.AnyAsync(w => w.Id == warehouseId && (w.IsActive || w.Id == profile.DefaultWarehouseId), ct))
        {
            throw new DomainException("既定の倉庫を選択してください。");
        }

        profile.DefaultWarehouseId = input.DefaultWarehouseId;
        profile.SealLayout = input.SealLayout;
        profile.InvoiceRegistrationNumber = registrationNumber;
        profile.PostalCode = input.PostalCode;
        profile.Address = input.Address?.Trim();
        profile.Phone = input.Phone?.Trim();
        profile.BankAccount = input.BankAccount?.Trim();
        profile.TaxRounding = input.TaxRounding;
        profile.TaxCalculationUnit = input.TaxCalculationUnit;
        profile.AmountRounding = input.AmountRounding;

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyException("他のユーザーが先に更新しました。画面を開き直してから、もう一度操作してください。", ex);
        }
    }
}
