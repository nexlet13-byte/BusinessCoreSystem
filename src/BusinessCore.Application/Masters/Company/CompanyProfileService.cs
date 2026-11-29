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
    [Display(Name = "会社名")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [StringLength(100, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string Name { get; set; } = string.Empty;

    [Display(Name = "登録番号")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [StringLength(20)]
    public string InvoiceRegistrationNumber { get; set; } = string.Empty;

    [Display(Name = "郵便番号")]
    [RegularExpression(@"^\d{3}-?\d{4}$", ErrorMessage = "{0}は 123-4567 の形式で入力してください。")]
    public string? PostalCode { get; set; }

    [Display(Name = "住所")]
    [StringLength(200, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? Address { get; set; }

    [Display(Name = "電話番号")]
    [StringLength(20, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? Phone { get; set; }

    [Display(Name = "振込先")]
    [StringLength(200, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? BankAccount { get; set; }

    [Display(Name = "消費税の端数処理")]
    [EnumDataType(typeof(RoundingMode))]
    public RoundingMode TaxRounding { get; set; } = RoundingMode.Floor;

    public string? RowVersion { get; set; }
}

public sealed class CompanyProfileService(IAppDbContext db)
{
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
            InvoiceRegistrationNumber = p.InvoiceRegistrationNumber,
            PostalCode = p.PostalCode,
            Address = p.Address,
            Phone = p.Phone,
            BankAccount = p.BankAccount,
            TaxRounding = p.TaxRounding,
            RowVersion = Convert.ToBase64String(p.RowVersion),
        };
    }

    public async Task UpdateAsync(CompanyProfileInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        var registrationNumber = InvoiceRegistrationNumber.Normalize(input.InvoiceRegistrationNumber);
        if (!InvoiceRegistrationNumber.IsValid(registrationNumber))
        {
            throw new DomainException("登録番号は「T」＋13桁の数字で入力してください。");
        }

        var profile = await db.CompanyProfiles.OrderBy(x => x.Id).FirstOrDefaultAsync(ct);
        if (profile is null)
        {
            profile = new CompanyProfile();
            db.CompanyProfiles.Add(profile);
        }
        else if (input.RowVersion is not null)
        {
            db.SetOriginalRowVersion(profile, Convert.FromBase64String(input.RowVersion));
        }

        profile.Name = input.Name.Trim();
        profile.InvoiceRegistrationNumber = registrationNumber;
        profile.PostalCode = input.PostalCode;
        profile.Address = input.Address?.Trim();
        profile.Phone = input.Phone?.Trim();
        profile.BankAccount = input.BankAccount?.Trim();
        profile.TaxRounding = input.TaxRounding;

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
