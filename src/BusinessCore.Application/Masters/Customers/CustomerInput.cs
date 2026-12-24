using System.ComponentModel.DataAnnotations;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Application.Masters.Customers;

/// <summary>得意先の登録・更新の入力。</summary>
public sealed class CustomerInput
{
    /// <summary>得意先コード。</summary>
    [Display(Name = "得意先コード")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [StringLength(10, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    [RegularExpression("^[A-Za-z0-9-]+$", ErrorMessage = "{0}は半角英数字とハイフンで入力してください。")]
    public string Code { get; set; } = string.Empty;

    /// <summary>得意先名。</summary>
    [Display(Name = "得意先名")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [StringLength(100, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string Name { get; set; } = string.Empty;

    /// <summary>得意先名のカナ。</summary>
    [Display(Name = "得意先名カナ")]
    [StringLength(100, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? NameKana { get; set; }

    /// <summary>敬称（御中／様）。</summary>
    [Display(Name = "敬称")]
    [Required(ErrorMessage = "{0}を選択してください。")]
    [StringLength(10)]
    public string Honorific { get; set; } = "御中";

    /// <summary>郵便番号。</summary>
    [Display(Name = "郵便番号")]
    [RegularExpression(@"^\d{3}-?\d{4}$", ErrorMessage = "{0}は 123-4567 の形式で入力してください。")]
    public string? PostalCode { get; set; }

    /// <summary>住所。</summary>
    [Display(Name = "住所")]
    [StringLength(200, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? Address { get; set; }

    /// <summary>電話番号。</summary>
    [Display(Name = "電話番号")]
    [StringLength(20, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? Phone { get; set; }

    /// <summary>請求先の得意先の Id。</summary>
    [Display(Name = "請求先")]
    public int? BillingCustomerId { get; set; }

    /// <summary>営業担当者の社員の Id。</summary>
    [Display(Name = "営業担当者")]
    public int? StaffEmployeeId { get; set; }

    /// <summary>決済の仕方（掛け・現金）。</summary>
    [Display(Name = "取引区分")]
    [EnumDataType(typeof(SettlementType))]
    public SettlementType SettlementType { get; set; } = SettlementType.Credit;

    /// <summary>締め方。</summary>
    [Display(Name = "締め方")]
    [EnumDataType(typeof(ClosingType))]
    public ClosingType ClosingType { get; set; } = ClosingType.Monthly;

    /// <summary>締日の入力欄。空欄は使わない。</summary>
    [Display(Name = "締日")]
    public List<int?> ClosingDays { get; set; } = [];

    /// <summary>入金予定日の決め方。</summary>
    [Display(Name = "入金予定の決め方")]
    [EnumDataType(typeof(PaymentTermType))]
    public PaymentTermType PaymentTerm { get; set; } = PaymentTermType.MonthAndDay;

    /// <summary>締日からの日数。</summary>
    [Display(Name = "締日からの日数")]
    [Range(0, 365, ErrorMessage = "{0}は{1}〜{2}で入力してください。")]
    public int PaymentDaysAfter { get; set; } = 30;

    /// <summary>入金予定月（0=当月）。</summary>
    [Display(Name = "入金月")]
    [Range(0, 3, ErrorMessage = "{0}は当月〜3か月後で選択してください。")]
    public int PaymentMonthOffset { get; set; } = 1;

    /// <summary>入金予定日（99は末日）。</summary>
    [Display(Name = "入金日")]
    [ClosingDayValue]
    public int PaymentDayValue { get; set; } = ClosingDay.EndOfMonthValue;

    /// <summary>売上の計上基準。</summary>
    [Display(Name = "売上計上基準")]
    [EnumDataType(typeof(RevenueRecognitionBasis))]
    public RevenueRecognitionBasis RevenueRecognitionBasis { get; set; } = RevenueRecognitionBasis.Shipment;

    /// <summary>入金予定日が休日の場合の扱い。</summary>
    [Display(Name = "入金日が休日の場合")]
    [EnumDataType(typeof(HolidayAdjustment))]
    public HolidayAdjustment? HolidayAdjustment { get; set; }

    /// <summary>帳票の印影欄の形式。</summary>
    [Display(Name = "帳票の印影")]
    [EnumDataType(typeof(ReportSealLayout))]
    public ReportSealLayout? SealLayout { get; set; }

    /// <summary>消費税の計算単位。</summary>
    [Display(Name = "消費税の計算単位")]
    [EnumDataType(typeof(TaxCalculationUnit))]
    public TaxCalculationUnit? TaxCalculationUnit { get; set; }

    /// <summary>輸出免税の取引か。</summary>
    [Display(Name = "輸出免税の取引")]
    public bool IsExportTrade { get; set; }

    /// <summary>消費税の端数処理。</summary>
    [Display(Name = "消費税の端数処理")]
    [EnumDataType(typeof(RoundingMode))]
    public RoundingMode? TaxRounding { get; set; }

    /// <summary>金額の端数処理。</summary>
    [Display(Name = "金額の端数処理")]
    [EnumDataType(typeof(RoundingMode))]
    public RoundingMode? AmountRounding { get; set; }

    /// <summary>楽観ロック用（Base64）。</summary>
    public string? RowVersion { get; set; }

    /// <summary>入力内容を得意先に反映する。</summary>
    /// <param name="customer">反映先の得意先。</param>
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
        customer.StaffEmployeeId = StaffEmployeeId;
        customer.SettlementType = SettlementType;
        customer.ClosingType = ClosingType;
        customer.ClosingDayValues = ClosingDays.OfType<int>().ToList();
        customer.PaymentTerm = PaymentTerm;
        customer.PaymentDaysAfter = PaymentDaysAfter;
        customer.PaymentMonthOffset = PaymentMonthOffset;
        customer.PaymentDayValue = PaymentDayValue;
        customer.RevenueRecognitionBasis = RevenueRecognitionBasis;
        customer.HolidayAdjustment = HolidayAdjustment;
        customer.SealLayout = SealLayout;
        customer.TaxCalculationUnit = TaxCalculationUnit;
        customer.IsExportTrade = IsExportTrade;
        customer.TaxRounding = TaxRounding;
        customer.AmountRounding = AmountRounding;
        customer.NormalizeTerms();
    }

    /// <summary>得意先から入力内容を作る。</summary>
    /// <param name="c">得意先。</param>
    /// <returns>入力内容。</returns>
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
        StaffEmployeeId = c.StaffEmployeeId,
        SettlementType = c.SettlementType,
        ClosingType = c.ClosingType,
        ClosingDays = c.ClosingDayValues.Select(v => (int?)v).ToList(),
        PaymentTerm = c.PaymentTerm,
        PaymentDaysAfter = c.PaymentDaysAfter,
        PaymentMonthOffset = c.PaymentMonthOffset,
        PaymentDayValue = c.PaymentDayValue,
        RevenueRecognitionBasis = c.RevenueRecognitionBasis,
        HolidayAdjustment = c.HolidayAdjustment,
        SealLayout = c.SealLayout,
        TaxCalculationUnit = c.TaxCalculationUnit,
        IsExportTrade = c.IsExportTrade,
        TaxRounding = c.TaxRounding,
        AmountRounding = c.AmountRounding,
        RowVersion = Convert.ToBase64String(c.RowVersion),
    };
}

/// <summary>入金日の値（1〜28、99=末日）を検証する。</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class ClosingDayValueAttribute : ValidationAttribute
{
    /// <summary>エラーメッセージを指定して作る。</summary>
    public ClosingDayValueAttribute()
        : base("{0}は1〜28日、または末日を選択してください。")
    {
    }

    /// <summary>入金日の値として使えるかを確かめる。</summary>
    /// <param name="value">入力値。</param>
    /// <returns>1～28か末日なら true。</returns>
    public override bool IsValid(object? value)
        => value is int v && (v is >= 1 and <= 28 || v == ClosingDay.EndOfMonthValue);
}
