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

    /// <summary>主要単位の位置（0=基準単位、1〜3=追加した単位の行）。受注・売上の入力で最初に選ばれる単位。</summary>
    [Display(Name = "主要単位")]
    [Range(0, ProductUnit.MaxCount - 1, ErrorMessage = "{0}が正しくありません。")]
    public int PrimaryUnitSlot { get; set; }

    /// <summary>在庫単位の位置（0=基準単位、1〜3=追加した単位の行）。在庫一覧・受払簿で最初に見る単位。</summary>
    [Display(Name = "在庫単位")]
    [Range(0, ProductUnit.MaxCount - 1, ErrorMessage = "{0}が正しくありません。")]
    public int StockUnitSlot { get; set; }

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

    /// <summary>主要単位・在庫単位の位置を、単位の Id にして商品に反映する（基準単位は空にする）。</summary>
    /// <param name="product">反映先の商品。</param>
    internal void ApplyDefaultUnits(Product product)
    {
        product.PrimaryUnitId = ResolveSlot(PrimaryUnitSlot, "主要単位");
        product.StockUnitId = ResolveSlot(StockUnitSlot, "在庫単位");
        product.ValidateDefaultUnits(Units.Where(u => !u.IsBlank).Select(u => u.UnitId!.Value).ToList());
    }

    /// <summary>位置から単位の Id を求める。</summary>
    /// <param name="slot">0=基準単位、n=追加した単位の n 行目。</param>
    /// <param name="label">項目名（エラーメッセージ用）。</param>
    /// <returns>単位の Id（基準単位は null）。</returns>
    private int? ResolveSlot(int slot, string label)
    {
        if (slot == 0)
        {
            return null;
        }

        var row = slot >= 1 && slot - 1 < Units.Count ? Units[slot - 1] : null;
        return row?.UnitId ?? throw new DomainException($"{label}に選んだ行の単位が空です。単位を入力するか、{label}を選び直してください。");
    }

    /// <summary>商品に保存された主要単位・在庫単位を、単位の行の位置にして入力に入れる。</summary>
    /// <param name="p">商品。</param>
    internal void LoadDefaultUnits(Product p)
    {
        ArgumentNullException.ThrowIfNull(p);
        PrimaryUnitSlot = SlotOf(p.PrimaryUnitId);
        StockUnitSlot = SlotOf(p.StockUnitId);
    }

    /// <summary>単位の Id から位置を求める。</summary>
    /// <param name="unitId">単位の Id（空は基準単位）。</param>
    /// <returns>0=基準単位、n=追加した単位の n 行目。</returns>
    private int SlotOf(int? unitId)
    {
        var index = unitId is null ? -1 : Units.FindIndex(u => u.UnitId == unitId);
        return index + 1;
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
