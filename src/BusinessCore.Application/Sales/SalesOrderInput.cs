using System.ComponentModel.DataAnnotations;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Application.Sales;

/// <summary>受注の登録・変更の入力。</summary>
public sealed class SalesOrderInput
{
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

public sealed class SalesOrderLineInput
{
    [Display(Name = "商品")]
    [Required(ErrorMessage = "{0}を選択してください。")]
    public int? ProductId { get; set; }

    [Display(Name = "数量")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [Range(typeof(decimal), "0.01", "999999", ErrorMessage = "{0}は{1}〜{2}で入力してください。")]
    public decimal? Quantity { get; set; }

    [Display(Name = "単価")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [Range(typeof(decimal), "0", "999999999", ErrorMessage = "{0}は{1}〜{2}で入力してください。")]
    public decimal? UnitPrice { get; set; }
}
