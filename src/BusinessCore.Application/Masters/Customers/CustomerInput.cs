using System.ComponentModel.DataAnnotations;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Application.Masters.Customers;

/// <summary>得意先の登録・更新の入力。</summary>
public sealed class CustomerInput
{
    [Display(Name = "得意先コード")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [StringLength(10, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    [RegularExpression("^[A-Za-z0-9-]+$", ErrorMessage = "{0}は半角英数字とハイフンで入力してください。")]
    public string Code { get; set; } = string.Empty;

    [Display(Name = "得意先名")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [StringLength(100, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string Name { get; set; } = string.Empty;

    [Display(Name = "得意先名カナ")]
    [StringLength(100, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? NameKana { get; set; }

    [Display(Name = "敬称")]
    [Required(ErrorMessage = "{0}を選択してください。")]
    [StringLength(10)]
    public string Honorific { get; set; } = "御中";

    [Display(Name = "郵便番号")]
    [RegularExpression(@"^\d{3}-?\d{4}$", ErrorMessage = "{0}は 123-4567 の形式で入力してください。")]
    public string? PostalCode { get; set; }

    [Display(Name = "住所")]
    [StringLength(200, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? Address { get; set; }

    [Display(Name = "電話番号")]
    [StringLength(20, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? Phone { get; set; }

    [Display(Name = "請求先")]
    public int? BillingCustomerId { get; set; }

    [Display(Name = "締日")]
    [ClosingDayValue]
    public int ClosingDayValue { get; set; } = ClosingDay.EndOfMonthValue;

    [Display(Name = "入金月")]
    [Range(0, 3, ErrorMessage = "{0}は当月〜3か月後で選択してください。")]
    public int PaymentMonthOffset { get; set; } = 1;

    [Display(Name = "入金日")]
    [ClosingDayValue]
    public int PaymentDayValue { get; set; } = ClosingDay.EndOfMonthValue;

    [Display(Name = "売上計上基準")]
    [EnumDataType(typeof(RevenueRecognitionBasis))]
    public RevenueRecognitionBasis RevenueRecognitionBasis { get; set; } = RevenueRecognitionBasis.Shipment;

    [Display(Name = "帳票の印影")]
    [EnumDataType(typeof(ReportSealLayout))]
    public ReportSealLayout? SealLayout { get; set; }

    [Display(Name = "消費税の計算単位")]
    [EnumDataType(typeof(TaxCalculationUnit))]
    public TaxCalculationUnit? TaxCalculationUnit { get; set; }

    [Display(Name = "消費税の端数処理")]
    [EnumDataType(typeof(RoundingMode))]
    public RoundingMode? TaxRounding { get; set; }

    [Display(Name = "金額の端数処理")]
    [EnumDataType(typeof(RoundingMode))]
    public RoundingMode? AmountRounding { get; set; }

    [Display(Name = "有効")]
    public bool IsActive { get; set; } = true;

    /// <summary>楽観ロック用（Base64）。</summary>
    public string? RowVersion { get; set; }

    internal void ApplyTo(Customer customer)
    {
        customer.Code = Code.Trim().ToUpperInvariant();
        customer.Name = Name.Trim();
        customer.NameKana = NameKana?.Trim();
        customer.Honorific = Honorific;
        customer.PostalCode = PostalCode;
        customer.Address = Address?.Trim();
        customer.Phone = Phone?.Trim();
        customer.BillingCustomerId = BillingCustomerId;
        customer.ClosingDayValue = ClosingDayValue;
        customer.PaymentMonthOffset = PaymentMonthOffset;
        customer.PaymentDayValue = PaymentDayValue;
        customer.RevenueRecognitionBasis = RevenueRecognitionBasis;
        customer.SealLayout = SealLayout;
        customer.TaxCalculationUnit = TaxCalculationUnit;
        customer.TaxRounding = TaxRounding;
        customer.AmountRounding = AmountRounding;
        customer.IsActive = IsActive;
    }

    internal static CustomerInput From(Customer c) => new()
    {
        Code = c.Code,
        Name = c.Name,
        NameKana = c.NameKana,
        Honorific = c.Honorific,
        PostalCode = c.PostalCode,
        Address = c.Address,
        Phone = c.Phone,
        BillingCustomerId = c.BillingCustomerId,
        ClosingDayValue = c.ClosingDayValue,
        PaymentMonthOffset = c.PaymentMonthOffset,
        PaymentDayValue = c.PaymentDayValue,
        RevenueRecognitionBasis = c.RevenueRecognitionBasis,
        SealLayout = c.SealLayout,
        TaxCalculationUnit = c.TaxCalculationUnit,
        TaxRounding = c.TaxRounding,
        AmountRounding = c.AmountRounding,
        IsActive = c.IsActive,
        RowVersion = Convert.ToBase64String(c.RowVersion),
    };
}

/// <summary>締日・入金日の値（1〜28、99=末日）を検証する。</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class ClosingDayValueAttribute : ValidationAttribute
{
    public ClosingDayValueAttribute()
        : base("{0}は1〜28日、または末日を選択してください。")
    {
    }

    public override bool IsValid(object? value)
        => value is int v && (v is >= 1 and <= 28 || v == ClosingDay.EndOfMonthValue);
}
