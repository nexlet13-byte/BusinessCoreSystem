using System.ComponentModel.DataAnnotations;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Application.Sales;

/// <summary>受注の登録・変更の入力。</summary>
public sealed class SalesOrderInput
{
    /// <summary>登録画面ごとの送信番号。同じ番号の2回目の送信は、二重に登録しない。</summary>
    public Guid? SubmissionToken { get; set; }

    /// <summary>変更中の受注（合計のプレビューで使う）。保存先は URL の Id で決める。</summary>
    public int? OrderId { get; set; }

    [Display(Name = "得意先")]
    [Required(ErrorMessage = "{0}を選択してください。")]
    public int? CustomerId { get; set; }

    [Display(Name = "納入先")]
    public int? DeliveryDestinationId { get; set; }

    [Display(Name = "納入先名")]
    [StringLength(100, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? DeliveryName { get; set; }

    [Display(Name = "郵便番号")]
    [RegularExpression(@"^\d{3}-?\d{4}$", ErrorMessage = "{0}は 123-4567 の形式で入力してください。")]
    public string? DeliveryPostalCode { get; set; }

    [Display(Name = "納入先住所")]
    [StringLength(200, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? DeliveryAddress { get; set; }

    [Display(Name = "納入先電話番号")]
    [StringLength(20, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? DeliveryPhone { get; set; }

    [Display(Name = "受注日")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [DataType(DataType.Date)]
    public DateOnly? OrderDate { get; set; }

    [Display(Name = "希望納期")]
    [DataType(DataType.Date)]
    public DateOnly? RequestedDeliveryDate { get; set; }

    [Display(Name = "担当者")]
    public int? StaffEmployeeId { get; set; }

    [Display(Name = "備考")]
    [StringLength(200, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? Note { get; set; }

    public List<SalesOrderLineInput> Lines { get; set; } = [];

    /// <summary>手入力の消費税（計算単位が「伝票」の得意先のみ）。</summary>
    public List<TaxAdjustmentInput> TaxAdjustments { get; set; } = [];

    public string? RowVersion { get; set; }
}

public sealed class TaxAdjustmentInput
{
    public TaxCategory TaxCategory { get; set; }

    [Display(Name = "消費税額")]
    public decimal? TaxAmount { get; set; }
}

/// <summary>商品か品名のどちらかが必要。</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class ProductOrNameAttribute : ValidationAttribute
{
    protected override ValidationResult? IsValid(object? value, ValidationContext validationContext)
    {
        ArgumentNullException.ThrowIfNull(validationContext);
        return value is null && validationContext.ObjectInstance is SalesOrderLineInput line && string.IsNullOrWhiteSpace(line.ProductName)
            ? new ValidationResult("商品を選択してください。", [nameof(SalesOrderLineInput.ProductId)])
            : ValidationResult.Success;
    }
}

public sealed class SalesOrderLineInput
{
    [Display(Name = "区分")]
    public int? LineCategoryId { get; set; }

    /// <summary>
    /// 商品を選ぶ区分では必須（区分の扱いで決まるので、サービスでも確認する）。
    /// 品名を入力する区分の画面は、区分名を品名の初期値にする。
    /// </summary>
    [Display(Name = "商品")]
    [ProductOrName]
    public int? ProductId { get; set; }

    [Display(Name = "品名")]
    [StringLength(100, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? ProductName { get; set; }

    [Display(Name = "単位")]
    [StringLength(10, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? Unit { get; set; }

    /// <summary>商品の行で選んだ単位の名称。空なら基準単位。</summary>
    [Display(Name = "単位")]
    [StringLength(10, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? ProductUnit { get; set; }

    /// <summary>商品の行の換算数量（選んだ単位1つが基準単位いくつか）。空ならマスタの値。</summary>
    [Display(Name = "換算数量")]
    [Range(typeof(decimal), "0.001", "999999.999", ErrorMessage = "{0}は{1}〜{2}で入力してください。")]
    public decimal? ConversionQuantity { get; set; }

    [Display(Name = "税区分")]
    public TaxCategory TaxCategory { get; set; } = TaxCategory.Standard;

    /// <summary>金額を数量×単価から変える場合だけ入力する（値引きなどもプラスで入力）。</summary>
    [Display(Name = "金額")]
    [Range(typeof(decimal), "-999999999", "999999999", ErrorMessage = "{0}は{1}〜{2}で入力してください。")]
    public decimal? Amount { get; set; }

    /// <summary>売上の調整の行で、調整する元の伝票番号（任意）。</summary>
    [Display(Name = "元伝票番号")]
    [StringLength(10, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? RelatedSlipNumber { get; set; }

    [Display(Name = "数量")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [Range(typeof(decimal), "0.01", "999999", ErrorMessage = "{0}は{1}〜{2}で入力してください。")]
    public decimal? Quantity { get; set; }

    [Display(Name = "単価")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [Range(typeof(decimal), "0", "999999999", ErrorMessage = "{0}は{1}〜{2}で入力してください。")]
    public decimal? UnitPrice { get; set; }
}
