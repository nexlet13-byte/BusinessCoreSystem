using System.ComponentModel.DataAnnotations;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Purchasing;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Application.Purchasing;

/// <summary>仕入返品の明細1行分の入力。</summary>
public sealed class PurchaseReturnLineInput
{
    /// <summary>商品の Id。</summary>
    [Display(Name = "商品")]
    [Required(ErrorMessage = "{0}を選択してください。")]
    public int? ProductId { get; set; }

    /// <summary>返品する数量（選んだ単位）。</summary>
    [Display(Name = "返品数量")]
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

    /// <summary>暫定の単価（税抜。選んだ単位あたり。買掛金から減らす額の単価）。</summary>
    [Display(Name = "単価")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [Range(typeof(decimal), "0", "999999999", ErrorMessage = "{0}は{1}〜{2}で入力してください。")]
    public decimal? UnitPrice { get; set; }
}

/// <summary>仕入返品の登録の入力。</summary>
public sealed class PurchaseReturnInput
{
    /// <summary>登録画面ごとの送信番号。同じ番号の2回目の送信は、二重に登録しない。</summary>
    public Guid? SubmissionToken { get; set; }

    /// <summary>仕入先の Id。</summary>
    [Display(Name = "仕入先")]
    [Required(ErrorMessage = "{0}を選択してください。")]
    public int? SupplierId { get; set; }

    /// <summary>返品する商品を出す倉庫の Id。</summary>
    [Display(Name = "出庫元の倉庫")]
    [Required(ErrorMessage = "{0}を選択してください。")]
    public int? WarehouseId { get; set; }

    /// <summary>返品日。</summary>
    [Display(Name = "返品日")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [DataType(DataType.Date)]
    public DateOnly? ReturnDate { get; set; }

    /// <summary>備考。</summary>
    [Display(Name = "備考")]
    [StringLength(PurchaseReturn.NoteMaxLength, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? Note { get; set; }

    /// <summary>明細。</summary>
    public List<PurchaseReturnLineInput> Lines { get; set; } = [];
}

/// <summary>仕入返品の検索条件。仕入先コードは完全一致、返品番号は部分一致。</summary>
/// <param name="ReturnNumber">返品番号（部分一致）。</param>
/// <param name="SupplierCode">仕入先コード（完全一致）。</param>
/// <param name="Status">状態。</param>
/// <param name="From">返品日の開始。</param>
/// <param name="To">返品日の終了。</param>
/// <param name="Page">ページ番号。</param>
public sealed record PurchaseReturnSearch(
    string? ReturnNumber = null, string? SupplierCode = null, PurchaseReturnStatus? Status = null, DateOnly? From = null, DateOnly? To = null, int Page = 1);

/// <summary>仕入返品の一覧の1行。</summary>
/// <param name="Id">返品の Id。</param>
/// <param name="ReturnNumber">返品番号。</param>
/// <param name="ReturnDate">返品日。</param>
/// <param name="SupplierName">仕入先名。</param>
/// <param name="WarehouseName">出庫元の倉庫名。</param>
/// <param name="AmountExcludingTax">税抜の合計（暫定）。</param>
/// <param name="Status">状態。</param>
public sealed record PurchaseReturnListItem(
    int Id, string ReturnNumber, DateOnly ReturnDate, string SupplierName, string WarehouseName, decimal AmountExcludingTax, PurchaseReturnStatus Status);

/// <summary>仕入返品詳細の明細の1行。</summary>
/// <param name="LineNo">行番号。</param>
/// <param name="ProductCode">商品コード。</param>
/// <param name="ProductName">品名。</param>
/// <param name="Unit">返品した単位。</param>
/// <param name="Quantity">返品した数量（返品した単位）。</param>
/// <param name="ConversionQuantity">換算数量。</param>
/// <param name="BaseUnit">基準単位。</param>
/// <param name="UnitPrice">暫定の単価（税抜）。</param>
/// <param name="TaxCategory">税区分。</param>
/// <param name="Amount">金額（税抜。買掛金から減らす額）。</param>
/// <param name="IssuedAmount">在庫から出した評価額。</param>
public sealed record PurchaseReturnLineDetail(
    int LineNo, string ProductCode, string ProductName, string Unit, decimal Quantity, decimal ConversionQuantity, string BaseUnit,
    decimal UnitPrice, TaxCategory TaxCategory, decimal Amount, decimal IssuedAmount);

/// <summary>仕入返品の詳細。</summary>
/// <param name="Id">返品の Id。</param>
/// <param name="ReturnNumber">返品番号。</param>
/// <param name="ReturnDate">返品日。</param>
/// <param name="SupplierCode">仕入先コード。</param>
/// <param name="SupplierName">仕入先名。</param>
/// <param name="WarehouseName">出庫元の倉庫名。</param>
/// <param name="Note">備考。</param>
/// <param name="Status">状態。</param>
/// <param name="Lines">明細。</param>
/// <param name="Totals">合計と消費税（暫定）。</param>
/// <param name="Journal">返品の仕訳。</param>
/// <param name="CancelJournal">取消の仕訳（取り消していなければ null）。</param>
/// <param name="CreatedBy">登録した人。</param>
/// <param name="CreatedAt">登録した日時（日本時間）。</param>
/// <param name="RowVersion">行バージョン。</param>
/// <param name="Invoice">仕入を確定した請求書の Id と社内番号（未仕入なら null）。</param>
public sealed record PurchaseReturnDetail(
    int Id, string ReturnNumber, DateOnly ReturnDate, string SupplierCode, string SupplierName, string WarehouseName, string? Note,
    PurchaseReturnStatus Status, IReadOnlyList<PurchaseReturnLineDetail> Lines, SalesOrderTotals Totals, JournalView? Journal, JournalView? CancelJournal,
    string CreatedBy, DateTime CreatedAt, string RowVersion, (int Id, string Number)? Invoice = null);
