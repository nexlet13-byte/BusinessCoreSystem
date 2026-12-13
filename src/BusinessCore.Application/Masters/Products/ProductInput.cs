using System.ComponentModel.DataAnnotations;
using BusinessCore.Application.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Application.Masters.Products;

/// <summary>商品の登録・更新の入力。</summary>
public sealed class ProductInput
{
    /// <summary>商品コード。</summary>
    [Display(Name = "商品コード")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [StringLength(20, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    [RegularExpression("^[A-Za-z0-9-]+$", ErrorMessage = "{0}は半角英数字とハイフンで入力してください。")]
    public string Code { get; set; } = string.Empty;

    /// <summary>商品名。</summary>
    [Display(Name = "商品名")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [StringLength(100, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string Name { get; set; } = string.Empty;

    /// <summary>単位の Id。</summary>
    [Display(Name = "単位")]
    [Required(ErrorMessage = "{0}を選択してください。")]
    public int? UnitId { get; set; }

    /// <summary>標準単価（税抜）。</summary>
    [Display(Name = "標準単価（税抜）")]
    [Range(typeof(decimal), "0", "999999999", ErrorMessage = "{0}は{1}〜{2}で入力してください。")]
    [MaxDecimalPlaces(3)]
    public decimal UnitPrice { get; set; }

    /// <summary>税区分。</summary>
    [Display(Name = "税区分")]
    [EnumDataType(typeof(TaxCategory))]
    public TaxCategory TaxCategory { get; set; } = TaxCategory.Standard;

    /// <summary>基準単位のほかに登録する単位。画面は空欄の行も送るので、空の行は保存しない。</summary>
    public List<ProductUnitInput> Units { get; set; } = [];

    /// <summary>画面を開いた時点の行バージョン。</summary>
    public string? RowVersion { get; set; }

    /// <summary>入力内容を商品に反映する。</summary>
    /// <param name="product">反映先の商品。</param>
    internal void ApplyTo(Product product)
    {
        product.Code = Code.Trim().ToUpperInvariant();
        product.Name = Name.Trim();
        product.UnitId = UnitId!.Value;
        product.UnitPrice = UnitPrice;
        product.TaxCategory = TaxCategory;
    }

    /// <summary>商品から入力内容を作る。</summary>
    /// <param name="p">商品。</param>
    /// <returns>入力内容。</returns>
    internal static ProductInput From(Product p) => new()
    {
        Code = p.Code,
        Name = p.Name,
        UnitId = p.UnitId,
        UnitPrice = p.UnitPrice,
        TaxCategory = p.TaxCategory,
        RowVersion = Convert.ToBase64String(p.RowVersion),
    };
}

/// <summary>商品に追加する単位1行分の入力。</summary>
public sealed class ProductUnitInput
{
    /// <summary>単位の Id。</summary>
    public int? UnitId { get; set; }

    /// <summary>換算数量。</summary>
    public decimal? ConversionQuantity { get; set; }

    /// <summary>この単位の単価。</summary>
    public decimal? UnitPrice { get; set; }

    /// <summary>何も入力されていない行か。</summary>
    public bool IsBlank => UnitId is null && ConversionQuantity is null && UnitPrice is null;
}
