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

    /// <summary>得意先の Id。</summary>
    [Display(Name = "得意先")]
    [Required(ErrorMessage = "{0}を選択してください。")]
    public int? CustomerId { get; set; }

    /// <summary>納入先マスタの Id。</summary>
    [Display(Name = "納入先")]
    public int? DeliveryDestinationId { get; set; }

    /// <summary>納入先名。</summary>
    [Display(Name = "納入先名")]
    [StringLength(100, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? DeliveryName { get; set; }

    /// <summary>納入先の郵便番号。</summary>
    [Display(Name = "郵便番号")]
    [RegularExpression(@"^\d{3}-?\d{4}$", ErrorMessage = "{0}は 123-4567 の形式で入力してください。")]
    public string? DeliveryPostalCode { get; set; }

    /// <summary>納入先の住所。</summary>
    [Display(Name = "納入先住所")]
    [StringLength(200, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? DeliveryAddress { get; set; }

    /// <summary>納入先の電話番号。</summary>
    [Display(Name = "納入先電話番号")]
    [StringLength(20, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? DeliveryPhone { get; set; }

    /// <summary>受注日。</summary>
    [Display(Name = "受注日")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [DataType(DataType.Date)]
    public DateOnly? OrderDate { get; set; }

    /// <summary>希望納期。</summary>
    [Display(Name = "希望納期")]
    [DataType(DataType.Date)]
    public DateOnly? RequestedDeliveryDate { get; set; }

    /// <summary>担当者（社員）の Id。</summary>
    [Display(Name = "担当者")]
    public int? StaffEmployeeId { get; set; }

    /// <summary>出荷元の倉庫（任意）。出荷の画面の倉庫の初期値になる。空欄なら会社マスタの既定の倉庫。</summary>
    [Display(Name = "出荷元の倉庫")]
    public int? WarehouseId { get; set; }

    /// <summary>備考。</summary>
    [Display(Name = "備考")]
    [StringLength(200, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? Note { get; set; }

    /// <summary>明細。</summary>
    public List<SalesOrderLineInput> Lines { get; set; } = [];

    /// <summary>
    /// 輸出免税の取引か。null は指定なし（新しい受注は得意先の設定、変更中の受注で得意先が同じなら保存した値）。
    /// 輸出免税の取引なら、商品の行の標準・軽減の区分が輸出免税になる。
    /// </summary>
    [Display(Name = "輸出免税の取引")]
    public bool? IsExportTrade { get; set; }

    /// <summary>手入力の消費税（計算単位が「伝票」の得意先のみ）。</summary>
    public List<TaxAdjustmentInput> TaxAdjustments { get; set; } = [];

    /// <summary>画面を開いた時点の行バージョン。</summary>
    public string? RowVersion { get; set; }
}

/// <summary>手入力した消費税額の入力。</summary>
public sealed class TaxAdjustmentInput
{
    /// <summary>税区分。</summary>
    public TaxCategory TaxCategory { get; set; }

    /// <summary>消費税額。</summary>
    [Display(Name = "消費税額")]
    public decimal? TaxAmount { get; set; }
}

/// <summary>商品か品名のどちらかが必要。</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class ProductOrNameAttribute : ValidationAttribute
{
    /// <summary>商品か品名が入力されているかを確かめる。</summary>
    /// <param name="value">商品の Id。</param>
    /// <param name="validationContext">検証の対象。</param>
    /// <returns>検証の結果。</returns>
    protected override ValidationResult? IsValid(object? value, ValidationContext validationContext)
    {
        ArgumentNullException.ThrowIfNull(validationContext);
        return value is null && validationContext.ObjectInstance is SalesOrderLineInput line && string.IsNullOrWhiteSpace(line.ProductName)
            ? new ValidationResult("商品を選択してください。", [nameof(SalesOrderLineInput.ProductId)])
            : ValidationResult.Success;
    }
}

/// <summary>受注の明細1行分の入力。</summary>
public sealed class SalesOrderLineInput
{
    /// <summary>区分の Id。</summary>
    [Display(Name = "区分")]
    public int? LineCategoryId { get; set; }

    /// <summary>
    /// 商品を選ぶ区分では必須（区分の扱いで決まるので、サービスでも確認する）。
    /// 品名を入力する区分の画面は、区分名を品名の初期値にする。
    /// </summary>
    [Display(Name = "商品")]
    [ProductOrName]
    public int? ProductId { get; set; }

    /// <summary>品名。</summary>
    [Display(Name = "品名")]
    [StringLength(100, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? ProductName { get; set; }

    /// <summary>単位。</summary>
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

    /// <summary>税区分。</summary>
    [Display(Name = "税区分")]
    public TaxCategory TaxCategory { get; set; } = TaxCategory.Standard;

    /// <summary>金額を数量×単価から変える場合だけ入力する（値引きなどもプラスで入力）。</summary>
    [Display(Name = "金額")]
    [Range(typeof(decimal), "-999999999", "999999999", ErrorMessage = "{0}は{1}〜{2}で入力してください。")]
    public decimal? Amount { get; set; }

    /// <summary>
    /// 直接売上の返品の行で、在庫管理の商品を在庫に戻すか（true。既定）、戻さず廃棄するか（false。原価も戻さない）。
    /// 返品以外の行と、在庫を管理しない商品の行では使わない。
    /// </summary>
    [Display(Name = "返品の扱い")]
    public bool ReturnToStock { get; set; } = true;

    /// <summary>売上の調整の行で、調整する元の伝票番号（任意）。</summary>
    [Display(Name = "元伝票番号")]
    [StringLength(10, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? RelatedSlipNumber { get; set; }

    /// <summary>数量。</summary>
    [Display(Name = "数量")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [Range(typeof(decimal), "0.01", "999999", ErrorMessage = "{0}は{1}〜{2}で入力してください。")]
    public decimal? Quantity { get; set; }

    /// <summary>単価。<see cref="IsTaxInclusive"/> が true なら税込、そうでなければ税抜。</summary>
    [Display(Name = "単価")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [Range(typeof(decimal), "0", "999999999", ErrorMessage = "{0}は{1}〜{2}で入力してください。")]
    public decimal? UnitPrice { get; set; }

    /// <summary>
    /// 単価が税込（内税）か。課税の区分の明細だけ。
    /// null（指定なし）の商品の行は、変更前の同じ商品の行の基準を引き継ぎ、なければ税抜（外税）にする。
    /// </summary>
    [Display(Name = "単価の基準")]
    public bool? IsTaxInclusive { get; set; }
}
