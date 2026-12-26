using System.ComponentModel.DataAnnotations;
using BusinessCore.Application.Common;
using BusinessCore.Domain.Common;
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

    /// <summary>標準単価。<see cref="IsPriceTaxInclusive"/> が true なら税込、そうでなければ税抜。</summary>
    [Display(Name = "標準単価")]
    [Range(typeof(decimal), "0", "999999999", ErrorMessage = "{0}は{1}〜{2}で入力してください。")]
    [MaxDecimalPlaces(3)]
    public decimal UnitPrice { get; set; }

    /// <summary>税区分。</summary>
    [Display(Name = "税区分")]
    [ProductTaxCategory]
    public TaxCategory TaxCategory { get; set; } = TaxCategory.Standard;

    /// <summary>単価（標準単価と、販売単位ごとの単価）が税込か。標準・軽減の商品だけ指定できる。</summary>
    [Display(Name = "単価は税込")]
    public bool IsPriceTaxInclusive { get; set; }

    /// <summary>在庫区分。</summary>
    [Display(Name = "在庫区分")]
    [EnumDataType(typeof(InventoryControl))]
    public InventoryControl InventoryControl { get; set; } = InventoryControl.None;

    /// <summary>在庫の評価方法。</summary>
    [Display(Name = "評価方法")]
    [EnumDataType(typeof(InventoryValuation))]
    public InventoryValuation InventoryValuation { get; set; } = InventoryValuation.MovingAverage;

    /// <summary>原価単価（基準単位あたり・税抜）。</summary>
    [Display(Name = "原価単価")]
    [Range(typeof(decimal), "0", "999999999", ErrorMessage = "{0}は{1}〜{2}で入力してください。")]
    [MaxDecimalPlaces(3)]
    public decimal CostPrice { get; set; }

    /// <summary>原価単価の更新方法。</summary>
    [Display(Name = "原価単価の更新方法")]
    [EnumDataType(typeof(CostUpdateMethod))]
    public CostUpdateMethod CostUpdateMethod { get; set; } = CostUpdateMethod.Fixed;

    /// <summary>
    /// 原価の項目（原価単価・更新方法・単位ごとの仕入単価）を扱ってよいか。専用機能「原価」の照会権限がある利用者だけ true。
    /// false のときは、原価の項目を画面に出さず、保存でも既存の値を変えない。サーバー側（コントローラー）で、画面の入力に関わらず決め直す。
    /// </summary>
    public bool IncludeCost { get; set; } = true;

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
        product.TaxCategory = TaxCategoryRules.ForProduct.Contains(TaxCategory)
            ? TaxCategory
            : throw new DomainException(ProductTaxCategoryAttribute.Message(TaxCategory));
        if (IsPriceTaxInclusive && !product.TaxCategory.IsTaxable())
        {
            throw new DomainException(PriceTaxInclusiveMessage);
        }

        product.IsPriceTaxInclusive = IsPriceTaxInclusive;

        product.InventoryControl = InventoryControl;
        product.InventoryValuation = InventoryValuation;
        if (IncludeCost)
        {
            product.CostPrice = CostPrice;
            product.CostUpdateMethod = CostUpdateMethod;
        }
        else if (InventoryControl == InventoryControl.None)
        {
            // 原価の欄が見えない利用者が「管理しない」にしたとき、更新方法が固定でないと直せないので、固定にそろえる（原価単価は変えない）。
            product.CostUpdateMethod = CostUpdateMethod.Fixed;
        }

        product.ValidateInventorySettings();
    }

    /// <summary>消費税額が出ない区分の商品を「単価は税込」にしたときの、エラーメッセージ。</summary>
    internal const string PriceTaxInclusiveMessage = "単価を税込にできるのは、税区分が標準・軽減の商品だけです。";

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
        IsPriceTaxInclusive = p.IsPriceTaxInclusive,
        InventoryControl = p.InventoryControl,
        InventoryValuation = p.InventoryValuation,
        CostPrice = p.CostPrice,
        CostUpdateMethod = p.CostUpdateMethod,
        RowVersion = Convert.ToBase64String(p.RowVersion),
    };
}

/// <summary>商品の税区分は、輸出免税以外（輸出免税は、取引で決まる）。</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class ProductTaxCategoryAttribute : ValidationAttribute
{
    /// <summary>商品に設定できない区分の、エラーメッセージ。</summary>
    /// <param name="category">税区分。</param>
    /// <returns>メッセージ。</returns>
    internal static string Message(TaxCategory category)
        => category == TaxCategory.ExportExempt
            ? "税区分に、輸出免税は選べません（輸出かどうかは取引で決まります）。"
            : "税区分が正しくありません。";

    /// <summary>税区分が商品に設定できる値かを確かめる。</summary>
    /// <param name="value">税区分。</param>
    /// <param name="validationContext">検証の対象。</param>
    /// <returns>検証の結果。</returns>
    protected override ValidationResult? IsValid(object? value, ValidationContext validationContext)
        => value is TaxCategory category && !TaxCategoryRules.ForProduct.Contains(category)
            ? new ValidationResult(Message(category), [validationContext?.MemberName ?? nameof(ProductInput.TaxCategory)])
            : ValidationResult.Success;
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

    /// <summary>この単位の仕入単価（税抜）。空なら「原価単価 × 換算数量」。</summary>
    public decimal? PurchasePrice { get; set; }

    /// <summary>何も入力されていない行か。</summary>
    public bool IsBlank => UnitId is null && ConversionQuantity is null && UnitPrice is null && PurchasePrice is null;
}
