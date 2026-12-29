using System.ComponentModel.DataAnnotations;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Purchasing;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Application.Purchasing;

/// <summary>発注の明細1行分の入力。</summary>
public sealed class PurchaseOrderLineInput
{
    /// <summary>商品の Id。</summary>
    [Display(Name = "商品")]
    [Required(ErrorMessage = "{0}を選択してください。")]
    public int? ProductId { get; set; }

    /// <summary>数量（発注した単位）。</summary>
    [Display(Name = "数量")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [Range(typeof(decimal), "0.01", "999999", ErrorMessage = "{0}は{1}〜{2}で入力してください。")]
    public decimal? Quantity { get; set; }

    /// <summary>選んだ単位の名称。空なら基準単位。</summary>
    [Display(Name = "単位")]
    [StringLength(10, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? ProductUnit { get; set; }

    /// <summary>換算数量（選んだ単位1つが基準単位いくつか）。空ならマスタの値。</summary>
    [Display(Name = "換算数量")]
    [Range(typeof(decimal), "0.001", "999999.999", ErrorMessage = "{0}は{1}〜{2}で入力してください。")]
    public decimal? ConversionQuantity { get; set; }

    /// <summary>単価（税抜。選んだ単位あたり）。</summary>
    [Display(Name = "単価")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [Range(typeof(decimal), "0", "999999999", ErrorMessage = "{0}は{1}〜{2}で入力してください。")]
    public decimal? UnitPrice { get; set; }
}

/// <summary>発注の登録・変更の入力。</summary>
public sealed class PurchaseOrderInput
{
    /// <summary>登録画面ごとの送信番号。同じ番号の2回目の送信は、二重に登録しない。</summary>
    public Guid? SubmissionToken { get; set; }

    /// <summary>変更中の発注（合計のプレビューで使う）。保存先は URL の Id で決める。</summary>
    public int? OrderId { get; set; }

    /// <summary>仕入先の Id。</summary>
    [Display(Name = "仕入先")]
    [Required(ErrorMessage = "{0}を選択してください。")]
    public int? SupplierId { get; set; }

    /// <summary>入荷先の倉庫の Id。</summary>
    [Display(Name = "入荷先の倉庫")]
    [Required(ErrorMessage = "{0}を選択してください。")]
    public int? WarehouseId { get; set; }

    /// <summary>発注日。</summary>
    [Display(Name = "発注日")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [DataType(DataType.Date)]
    public DateOnly? OrderDate { get; set; }

    /// <summary>納期。</summary>
    [Display(Name = "納期")]
    [DataType(DataType.Date)]
    public DateOnly? ExpectedDate { get; set; }

    /// <summary>備考。</summary>
    [Display(Name = "備考")]
    [StringLength(PurchaseOrder.NoteMaxLength, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? Note { get; set; }

    /// <summary>明細。</summary>
    public List<PurchaseOrderLineInput> Lines { get; set; } = [];

    /// <summary>画面を開いた時点の行バージョン。</summary>
    public string? RowVersion { get; set; }
}

/// <summary>発注一覧の検索条件。発注番号は部分一致、仕入先コードは完全一致。</summary>
/// <param name="OrderNumber">発注番号（部分一致）。</param>
/// <param name="SupplierCode">仕入先コード（完全一致）。</param>
/// <param name="Status">状態。</param>
/// <param name="From">発注日の開始。</param>
/// <param name="To">発注日の終了。</param>
/// <param name="Page">ページ番号。</param>
public sealed record PurchaseOrderSearch(
    string? OrderNumber = null, string? SupplierCode = null, PurchaseOrderStatus? Status = null,
    DateOnly? From = null, DateOnly? To = null, int Page = 1);

/// <summary>発注一覧の1行。</summary>
/// <param name="Id">発注の Id。</param>
/// <param name="OrderNumber">発注番号。</param>
/// <param name="OrderDate">発注日。</param>
/// <param name="ExpectedDate">納期。</param>
/// <param name="SupplierName">仕入先名。</param>
/// <param name="WarehouseName">入荷先の倉庫名。</param>
/// <param name="AmountExcludingTax">税抜の合計。</param>
/// <param name="Status">状態。</param>
public sealed record PurchaseOrderListItem(
    int Id, string OrderNumber, DateOnly OrderDate, DateOnly? ExpectedDate, string SupplierName, string WarehouseName,
    decimal AmountExcludingTax, PurchaseOrderStatus Status);

/// <summary>発注詳細の明細の1行。</summary>
/// <param name="LineNo">行番号。</param>
/// <param name="ProductCode">商品コード。</param>
/// <param name="ProductName">品名。</param>
/// <param name="Unit">発注した単位。</param>
/// <param name="Quantity">数量（発注した単位）。</param>
/// <param name="ConversionQuantity">換算数量。</param>
/// <param name="BaseUnit">基準単位。</param>
/// <param name="UnitPrice">単価（税抜）。</param>
/// <param name="TaxCategory">税区分。</param>
/// <param name="Amount">金額（税抜）。</param>
/// <param name="RemainingQuantity">発注残（基準単位）。</param>
/// <param name="ReceivedQuantity">入荷した数量（基準単位）。</param>
public sealed record PurchaseOrderLineDetail(
    int LineNo, string ProductCode, string ProductName, string Unit, decimal Quantity, decimal ConversionQuantity, string BaseUnit,
    decimal UnitPrice, TaxCategory TaxCategory, decimal Amount, decimal RemainingQuantity, decimal ReceivedQuantity);

/// <summary>発注の詳細に出す、その発注から入荷した入荷の1件。</summary>
/// <param name="Id">入荷の Id。</param>
/// <param name="ReceivingNumber">入荷番号。</param>
/// <param name="ReceivingDate">入荷日。</param>
/// <param name="Status">状態。</param>
public sealed record PurchaseOrderReceivingItem(int Id, string ReceivingNumber, DateOnly ReceivingDate, ReceivingStatus Status);

/// <summary>発注の詳細。</summary>
/// <param name="Id">発注の Id。</param>
/// <param name="OrderNumber">発注番号。</param>
/// <param name="OrderDate">発注日。</param>
/// <param name="ExpectedDate">納期。</param>
/// <param name="SupplierCode">仕入先コード。</param>
/// <param name="SupplierName">仕入先名。</param>
/// <param name="WarehouseName">入荷先の倉庫名。</param>
/// <param name="Note">備考。</param>
/// <param name="Status">状態。</param>
/// <param name="CanModify">変更ができるか（発注済で、入荷の記録がない）。</param>
/// <param name="CanCancel">取消ができるか（発注済）。</param>
/// <param name="CanReceive">入荷できるか（発注済か一部入荷）。</param>
/// <param name="Receivings">この発注から入荷した入荷（取消を含む）。</param>
/// <param name="Lines">明細。</param>
/// <param name="Totals">合計と消費税。</param>
/// <param name="CreatedBy">登録した人。</param>
/// <param name="CreatedAt">登録した日時（日本時間）。</param>
/// <param name="RowVersion">行バージョン。</param>
public sealed record PurchaseOrderDetail(
    int Id, string OrderNumber, DateOnly OrderDate, DateOnly? ExpectedDate, string SupplierCode, string SupplierName, string WarehouseName,
    string? Note, PurchaseOrderStatus Status, bool CanModify, bool CanCancel, bool CanReceive, IReadOnlyList<PurchaseOrderReceivingItem> Receivings,
    IReadOnlyList<PurchaseOrderLineDetail> Lines, SalesOrderTotals Totals,
    string CreatedBy, DateTime CreatedAt, string RowVersion);

/// <summary>入荷予定の検索条件。仕入先コードは完全一致。</summary>
/// <param name="SupplierCode">仕入先コード（完全一致）。</param>
/// <param name="WarehouseId">入荷先の倉庫の Id。</param>
/// <param name="To">納期の終わり（この日までに入荷する予定のものだけ）。</param>
/// <param name="Page">ページ番号。</param>
/// <param name="From">納期の始まり（この日以降に入荷する予定のものだけ）。</param>
public sealed record ReceiptScheduleSearch(
    string? SupplierCode = null, int? WarehouseId = null, DateOnly? To = null, int Page = 1, DateOnly? From = null);

/// <summary>入荷予定（発注残のある明細）の1行。</summary>
/// <param name="OrderId">発注の Id。</param>
/// <param name="OrderNumber">発注番号。</param>
/// <param name="LineNo">行番号。</param>
/// <param name="ExpectedDate">納期。</param>
/// <param name="SupplierName">仕入先名。</param>
/// <param name="WarehouseName">入荷先の倉庫名。</param>
/// <param name="ProductCode">商品コード。</param>
/// <param name="ProductName">品名。</param>
/// <param name="Unit">発注した単位。</param>
/// <param name="Quantity">数量（発注した単位）。</param>
/// <param name="RemainingQuantity">発注残（基準単位）。</param>
/// <param name="BaseUnit">基準単位。</param>
/// <param name="IsOverdue">納期を過ぎているか。</param>
public sealed record ReceiptScheduleItem(
    int OrderId, string OrderNumber, int LineNo, DateOnly? ExpectedDate, string SupplierName, string WarehouseName, string ProductCode,
    string ProductName, string Unit, decimal Quantity, decimal RemainingQuantity, string BaseUnit, bool IsOverdue);
