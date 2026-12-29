using System.ComponentModel.DataAnnotations;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Purchasing;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Application.Purchasing;

/// <summary>請求書の、入荷の明細に結びつく行の入力。</summary>
public sealed class InvoiceLineInput
{
    /// <summary>入荷の明細の Id。</summary>
    public int ReceivingLineId { get; set; }

    /// <summary>請求数量（入荷した単位）。</summary>
    [Display(Name = "請求数量")]
    [Range(typeof(decimal), "0.01", "999999", ErrorMessage = "{0}は{1}〜{2}で入力してください。")]
    public decimal? Quantity { get; set; }

    /// <summary>請求書の単価（税抜。入荷した単位あたり）。</summary>
    [Display(Name = "単価")]
    [Range(typeof(decimal), "0", "999999999", ErrorMessage = "{0}は{1}〜{2}で入力してください。")]
    public decimal? UnitPrice { get; set; }

    /// <summary>請求書の金額（税抜）。空なら数量×単価。</summary>
    [Display(Name = "金額")]
    [Range(typeof(decimal), "0", "999999999", ErrorMessage = "{0}は{1}〜{2}で入力してください。")]
    public decimal? Amount { get; set; }
}

/// <summary>請求書の、仕入返品の明細に結びつく行（仕入先の赤伝）の入力。数量と金額はプラスで入れる。</summary>
public sealed class InvoiceReturnLineInput
{
    /// <summary>仕入返品の明細の Id。</summary>
    public int ReturnLineId { get; set; }

    /// <summary>返品の数量（返品した単位。プラスで入れる）。</summary>
    [Display(Name = "返品数量")]
    [Range(typeof(decimal), "0.01", "999999", ErrorMessage = "{0}は{1}〜{2}で入力してください。")]
    public decimal? Quantity { get; set; }

    /// <summary>赤伝の単価（税抜。返品した単位あたり）。</summary>
    [Display(Name = "単価")]
    [Range(typeof(decimal), "0", "999999999", ErrorMessage = "{0}は{1}〜{2}で入力してください。")]
    public decimal? UnitPrice { get; set; }

    /// <summary>赤伝の金額（税抜。プラスで入れる）。空なら数量×単価。</summary>
    [Display(Name = "金額")]
    [Range(typeof(decimal), "0", "999999999", ErrorMessage = "{0}は{1}〜{2}で入力してください。")]
    public decimal? Amount { get; set; }
}

/// <summary>請求書の、入荷に結びつかない行（送料・経費・値引き・割戻しなど）の入力。</summary>
public sealed class InvoiceFreeLineInput
{
    /// <summary>勘定科目の Id。</summary>
    [Display(Name = "勘定科目")]
    public int? AccountId { get; set; }

    /// <summary>摘要。</summary>
    [Display(Name = "摘要")]
    [StringLength(SupplierInvoice.DescriptionMaxLength, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? Description { get; set; }

    /// <summary>税区分。</summary>
    [Display(Name = "税区分")]
    public TaxCategory TaxCategory { get; set; } = TaxCategory.Standard;

    /// <summary>金額（税抜。値引き・割戻しはマイナス）。</summary>
    [Display(Name = "金額")]
    [Range(typeof(decimal), "-999999999", "999999999", ErrorMessage = "{0}は{1}〜{2}で入力してください。")]
    public decimal? Amount { get; set; }

    /// <summary>何も入力していない行か。</summary>
    public bool IsBlank => AccountId is null && string.IsNullOrWhiteSpace(Description) && Amount is null;
}

/// <summary>仕入先の請求書（仕入の確定）の入力。</summary>
public sealed class SupplierInvoiceInput
{
    /// <summary>登録画面ごとの送信番号。同じ番号の2回目の送信は、二重に登録しない。</summary>
    public Guid? SubmissionToken { get; set; }

    /// <summary>仕入先の Id。</summary>
    [Display(Name = "仕入先")]
    [Required(ErrorMessage = "{0}を選択してください。")]
    public int? SupplierId { get; set; }

    /// <summary>仕入先が付けた請求書番号。</summary>
    [Display(Name = "請求書番号")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [StringLength(SupplierInvoice.SupplierNumberMaxLength, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? SupplierInvoiceNumber { get; set; }

    /// <summary>請求日。</summary>
    [Display(Name = "請求日")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [DataType(DataType.Date)]
    public DateOnly? InvoiceDate { get; set; }

    /// <summary>支払期日。</summary>
    [Display(Name = "支払期日")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [DataType(DataType.Date)]
    public DateOnly? DueDate { get; set; }

    /// <summary>備考。</summary>
    [Display(Name = "備考")]
    [StringLength(SupplierInvoice.NoteMaxLength, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? Note { get; set; }

    /// <summary>突き合わせる入荷の Id（選んだ入荷。明細は、すべて請求書に載せる）。</summary>
    public List<int> ReceivingIds { get; set; } = [];

    /// <summary>突き合わせる仕入返品の Id（選んだ返品。明細は、すべて請求書に載せる）。</summary>
    public List<int> ReturnIds { get; set; } = [];

    /// <summary>入荷の明細に結びつく行（選んだ入荷の、すべての明細）。</summary>
    public List<InvoiceLineInput> Lines { get; set; } = [];

    /// <summary>仕入返品の明細に結びつく行（選んだ返品の、すべての明細。仕入先の赤伝）。</summary>
    public List<InvoiceReturnLineInput> ReturnLines { get; set; } = [];

    /// <summary>入荷に結びつかない行。</summary>
    public List<InvoiceFreeLineInput> FreeLines { get; set; } = [];

    /// <summary>請求書に書かれた消費税額（税区分ごと。空欄は自社の計算）。</summary>
    public List<TaxAdjustmentInput> TaxAdjustments { get; set; } = [];
}

/// <summary>未仕入の入荷（仕入を確定できる入荷）の明細。</summary>
/// <param name="ReceivingLineId">入荷の明細の Id。</param>
/// <param name="LineNo">行番号。</param>
/// <param name="ProductCode">商品コード。</param>
/// <param name="ProductName">品名。</param>
/// <param name="Unit">入荷した単位。</param>
/// <param name="AcceptedQuantity">合格した数量（入荷した単位）。</param>
/// <param name="UnitPrice">暫定の単価（税抜）。</param>
/// <param name="Amount">暫定の金額（税抜）。</param>
public sealed record UnpurchasedLine(
    int ReceivingLineId, int LineNo, string ProductCode, string ProductName, string Unit, decimal AcceptedQuantity, decimal UnitPrice, decimal Amount);

/// <summary>未仕入の入荷（入荷済みで、請求書で仕入を確定していない入荷）。</summary>
/// <param name="Id">入荷の Id。</param>
/// <param name="ReceivingNumber">入荷番号。</param>
/// <param name="ReceivingDate">入荷日。</param>
/// <param name="SupplierId">仕入先の Id。</param>
/// <param name="SupplierCode">仕入先コード。</param>
/// <param name="SupplierName">仕入先名。</param>
/// <param name="Warehouse">倉庫。</param>
/// <param name="Amount">暫定の税抜金額。</param>
/// <param name="Tax">暫定の消費税。</param>
/// <param name="Lines">明細。</param>
public sealed record UnpurchasedReceiving(
    int Id, string ReceivingNumber, DateOnly ReceivingDate, int SupplierId, string SupplierCode, string SupplierName, string Warehouse,
    decimal Amount, decimal Tax, IReadOnlyList<UnpurchasedLine> Lines);

/// <summary>未仕入の仕入返品の明細。</summary>
/// <param name="ReturnLineId">返品の明細の Id。</param>
/// <param name="LineNo">行番号。</param>
/// <param name="ProductCode">商品コード。</param>
/// <param name="ProductName">品名。</param>
/// <param name="Unit">返品した単位。</param>
/// <param name="Quantity">返品した数量（返品した単位）。</param>
/// <param name="UnitPrice">暫定の単価（税抜）。</param>
/// <param name="Amount">暫定の金額（税抜）。</param>
public sealed record UnpurchasedReturnLine(
    int ReturnLineId, int LineNo, string ProductCode, string ProductName, string Unit, decimal Quantity, decimal UnitPrice, decimal Amount);

/// <summary>未仕入の仕入返品（返品済みで、請求書の赤伝で確定していない返品）。</summary>
/// <param name="Id">返品の Id。</param>
/// <param name="ReturnNumber">返品番号。</param>
/// <param name="ReturnDate">返品日。</param>
/// <param name="SupplierId">仕入先の Id。</param>
/// <param name="SupplierCode">仕入先コード。</param>
/// <param name="SupplierName">仕入先名。</param>
/// <param name="Warehouse">出庫元の倉庫。</param>
/// <param name="Amount">暫定の税抜金額。</param>
/// <param name="Tax">暫定の消費税。</param>
/// <param name="Lines">明細。</param>
public sealed record UnpurchasedReturn(
    int Id, string ReturnNumber, DateOnly ReturnDate, int SupplierId, string SupplierCode, string SupplierName, string Warehouse,
    decimal Amount, decimal Tax, IReadOnlyList<UnpurchasedReturnLine> Lines);

/// <summary>請求書の検索条件。</summary>
/// <param name="InvoiceNumber">社内番号（部分一致）。</param>
/// <param name="SupplierInvoiceNumber">仕入先の請求書番号（部分一致）。</param>
/// <param name="SupplierCode">仕入先コード。</param>
/// <param name="Status">状態。</param>
/// <param name="From">請求日の開始。</param>
/// <param name="To">請求日の終了。</param>
/// <param name="Page">ページ番号。</param>
public sealed record SupplierInvoiceSearch(
    string? InvoiceNumber = null, string? SupplierInvoiceNumber = null, string? SupplierCode = null, SupplierInvoiceStatus? Status = null,
    DateOnly? From = null, DateOnly? To = null, int Page = 1);

/// <summary>請求書の一覧の1行。</summary>
/// <param name="Id">請求書の Id。</param>
/// <param name="InvoiceNumber">社内番号。</param>
/// <param name="SupplierInvoiceNumber">仕入先の請求書番号。</param>
/// <param name="InvoiceDate">請求日。</param>
/// <param name="DueDate">支払期日。</param>
/// <param name="SupplierName">仕入先名。</param>
/// <param name="Amount">請求額（税込）。</param>
/// <param name="Status">状態。</param>
public sealed record SupplierInvoiceListItem(
    int Id, string InvoiceNumber, string SupplierInvoiceNumber, DateOnly InvoiceDate, DateOnly DueDate, string SupplierName,
    decimal Amount, SupplierInvoiceStatus Status);

/// <summary>請求書の明細の表示。</summary>
/// <param name="LineNo">行番号。</param>
/// <param name="ProductCode">商品コード（入荷に結びつく行）。</param>
/// <param name="Description">品名または摘要。</param>
/// <param name="AccountName">勘定科目名（入荷に結びつかない行）。</param>
/// <param name="Unit">単位。</param>
/// <param name="Quantity">請求数量。</param>
/// <param name="UnitPrice">単価。</param>
/// <param name="TaxCategory">税区分。</param>
/// <param name="Amount">請求書の金額（税抜）。</param>
/// <param name="ProvisionalAmount">入荷の暫定の金額（結びつく行）。</param>
/// <param name="IsLinked">入荷に結びつく行か。</param>
public sealed record SupplierInvoiceLineDetail(
    int LineNo, string ProductCode, string Description, string? AccountName, string? Unit, decimal Quantity, decimal UnitPrice,
    TaxCategory TaxCategory, decimal Amount, decimal ProvisionalAmount, bool IsLinked)
{
    /// <summary>請求額と暫定額の差（結びつく行だけ）。</summary>
    public decimal Difference => IsLinked ? Amount - ProvisionalAmount : 0;
}

/// <summary>請求書の税率ごとの内訳の表示。</summary>
/// <param name="Label">税率の表示。</param>
/// <param name="AmountExcludingTax">税抜金額。</param>
/// <param name="TaxAmount">消費税額（請求書の額）。</param>
/// <param name="CalculatedTaxAmount">自社の計算の消費税額。</param>
/// <param name="IsEntered">請求書の額を入力したか。</param>
public sealed record SupplierInvoiceTaxDetail(string Label, decimal AmountExcludingTax, decimal TaxAmount, decimal CalculatedTaxAmount, bool IsEntered);

/// <summary>請求書の詳細。</summary>
/// <param name="Id">Id。</param>
/// <param name="InvoiceNumber">社内番号。</param>
/// <param name="SupplierInvoiceNumber">仕入先の請求書番号。</param>
/// <param name="InvoiceDate">請求日。</param>
/// <param name="DueDate">支払期日。</param>
/// <param name="SupplierCode">仕入先コード。</param>
/// <param name="SupplierName">仕入先名。</param>
/// <param name="Note">備考。</param>
/// <param name="Status">状態。</param>
/// <param name="Lines">明細。</param>
/// <param name="Taxes">税率ごとの内訳。</param>
/// <param name="AmountExcludingTax">税抜の合計。</param>
/// <param name="TaxAmount">消費税の合計。</param>
/// <param name="PriceVariance">仕入価格差異。</param>
/// <param name="TaxVariance">消費税の差。</param>
/// <param name="Receivings">突き合わせた入荷（Id と番号）。</param>
/// <param name="Returns">突き合わせた仕入返品（Id と番号）。</param>
/// <param name="Journal">確定の仕訳（なければ null）。</param>
/// <param name="CancelJournal">取消の仕訳。</param>
/// <param name="CreatedBy">登録者。</param>
/// <param name="CreatedAt">登録日時。</param>
/// <param name="RowVersion">行バージョン。</param>
public sealed record SupplierInvoiceDetail(
    int Id, string InvoiceNumber, string SupplierInvoiceNumber, DateOnly InvoiceDate, DateOnly DueDate, string SupplierCode, string SupplierName,
    string? Note, SupplierInvoiceStatus Status, IReadOnlyList<SupplierInvoiceLineDetail> Lines, IReadOnlyList<SupplierInvoiceTaxDetail> Taxes,
    decimal AmountExcludingTax, decimal TaxAmount, decimal PriceVariance, decimal TaxVariance,
    IReadOnlyList<(int Id, string Number)> Receivings, IReadOnlyList<(int Id, string Number)> Returns, JournalView? Journal, JournalView? CancelJournal,
    string CreatedBy, DateTime CreatedAt, string RowVersion)
{
    /// <summary>請求額（税込）。</summary>
    public decimal AmountIncludingTax => AmountExcludingTax + TaxAmount;
}
