using System.ComponentModel.DataAnnotations;

namespace BusinessCore.Application.Sales;

/// <summary>受注を通さない直接売上の入力。明細は受注と同じ形。</summary>
public sealed class DirectSaleInput
{
    /// <summary>登録画面ごとの送信番号。同じ番号の2回目の送信は、二重に登録しない。</summary>
    public Guid? SubmissionToken { get; set; }

    /// <summary>得意先の Id。</summary>
    [Display(Name = "得意先")]
    [Required(ErrorMessage = "{0}を選択してください。")]
    public int? CustomerId { get; set; }

    /// <summary>売上日。</summary>
    [Display(Name = "売上日")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [DataType(DataType.Date)]
    public DateOnly? SalesDate { get; set; }

    /// <summary>空欄なら売上日。</summary>
    [Display(Name = "請求日")]
    [DataType(DataType.Date)]
    public DateOnly? BillingDate { get; set; }

    /// <summary>
    /// 担当者の社員の Id。空欄なら、調整の元伝票の担当者と部署、得意先の営業担当者（退職していれば、マイナスだけの伝票に限る）、入力した人の順で決める
    /// （返品・値引き・調整を事務や管理者が入力しても、その得意先の営業担当者の売上として集計されるように）。
    /// </summary>
    [Display(Name = "担当者")]
    public int? StaffEmployeeId { get; set; }

    /// <summary>
    /// 在庫を動かす倉庫（在庫管理の商品を売る・サンプルにする・返品で戻すときに必須。会社マスタの既定の倉庫を画面の初期値にする）。
    /// </summary>
    [Display(Name = "倉庫")]
    public int? WarehouseId { get; set; }

    /// <summary>備考。</summary>
    [Display(Name = "備考")]
    [StringLength(200, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? Note { get; set; }

    /// <summary>明細。</summary>
    public List<SalesOrderLineInput> Lines { get; set; } = [];

    /// <summary>
    /// 輸出免税の取引か。null は指定なし（得意先の設定）。
    /// 輸出免税の取引なら、商品の行の標準・軽減の区分が輸出免税になる。
    /// </summary>
    [Display(Name = "輸出免税の取引")]
    public bool? IsExportTrade { get; set; }

    /// <summary>手入力した消費税額。</summary>
    public List<TaxAdjustmentInput> TaxAdjustments { get; set; } = [];
}
