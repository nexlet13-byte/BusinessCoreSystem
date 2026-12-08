using System.ComponentModel.DataAnnotations;
using BusinessCore.Application.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Application.Masters.Products;

/// <summary>商品の登録・更新の入力。</summary>
public sealed class ProductInput
{
    [Display(Name = "商品コード")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [StringLength(20, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    [RegularExpression("^[A-Za-z0-9-]+$", ErrorMessage = "{0}は半角英数字とハイフンで入力してください。")]
    public string Code { get; set; } = string.Empty;

    [Display(Name = "商品名")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [StringLength(100, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string Name { get; set; } = string.Empty;

    [Display(Name = "単位")]
    [Required(ErrorMessage = "{0}を選択してください。")]
    public int? UnitId { get; set; }

    [Display(Name = "標準単価（税抜）")]
    [Range(typeof(decimal), "0", "999999999", ErrorMessage = "{0}は{1}〜{2}で入力してください。")]
    [MaxDecimalPlaces(3)]
    public decimal UnitPrice { get; set; }

    [Display(Name = "税区分")]
    [EnumDataType(typeof(TaxCategory))]
    public TaxCategory TaxCategory { get; set; } = TaxCategory.Standard;

    [Display(Name = "有効")]
    public bool IsActive { get; set; } = true;

    /// <summary>基準単位のほかに登録する単位。画面は空欄の行も送るので、空の行は保存しない。</summary>
    public List<ProductUnitInput> Units { get; set; } = [];

    public string? RowVersion { get; set; }

    internal void ApplyTo(Product product)
    {
        product.Code = Code.Trim().ToUpperInvariant();
        product.Name = Name.Trim();
        product.UnitId = UnitId!.Value;
        product.UnitPrice = UnitPrice;
        product.TaxCategory = TaxCategory;
        product.IsActive = IsActive;
    }

    internal static ProductInput From(Product p) => new()
    {
        Code = p.Code,
        Name = p.Name,
        UnitId = p.UnitId,
        UnitPrice = p.UnitPrice,
        TaxCategory = p.TaxCategory,
        IsActive = p.IsActive,
        RowVersion = Convert.ToBase64String(p.RowVersion),
    };
}

/// <summary>商品に追加する単位1行分の入力。</summary>
public sealed class ProductUnitInput
{
    public int? UnitId { get; set; }

    public decimal? ConversionQuantity { get; set; }

    public decimal? UnitPrice { get; set; }

    public bool IsBlank => UnitId is null && ConversionQuantity is null && UnitPrice is null;
}
