using BusinessCore.Application.Lookup;
using BusinessCore.Domain.Accounting;
using System.ComponentModel.DataAnnotations;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;

namespace BusinessCore.Application.Sales;

/// <summary>出荷の登録の入力。</summary>
public sealed class SalesSlipInput
{
    /// <summary>登録画面ごとの送信番号。同じ番号の2回目の送信は、二重に登録しない。</summary>
    public Guid? SubmissionToken { get; set; }

    /// <summary>出荷する受注の Id。</summary>
    public int OrderId { get; set; }

    /// <summary>空欄なら当日（受注日より前なら受注日）。</summary>
    [Display(Name = "起票日")]
    [DataType(DataType.Date)]
    public DateOnly? IssueDate { get; set; }

    /// <summary>出荷日。</summary>
    [Display(Name = "出荷日")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [DataType(DataType.Date)]
    public DateOnly? ShipmentDate { get; set; }

    /// <summary>空欄なら出荷日。</summary>
    [Display(Name = "納品日")]
    [DataType(DataType.Date)]
    public DateOnly? DeliveryDate { get; set; }

    /// <summary>空欄なら計上日。</summary>
    [Display(Name = "請求日")]
    [DataType(DataType.Date)]
    public DateOnly? BillingDate { get; set; }

    /// <summary>備考。</summary>
    [Display(Name = "備考")]
    [StringLength(200, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? Note { get; set; }

    /// <summary>出荷元の倉庫の Id（在庫管理の商品を出荷するときだけ使う。空なら会社マスタの既定の倉庫）。</summary>
    [Display(Name = "出荷元の倉庫")]
    public int? WarehouseId { get; set; }

    /// <summary>出荷する明細。</summary>
    public List<ShipLineInput> Lines { get; set; } = [];

    /// <summary>手入力の消費税（計算単位が「伝票」の場合のみ）。</summary>
    public List<TaxAdjustmentInput> TaxAdjustments { get; set; } = [];

    /// <summary>受注の行バージョン。画面を開いた後に受注が変わっていたら登録しない。</summary>
    public string? OrderRowVersion { get; set; }
}

/// <summary>請求前の伝票の訂正の入力。</summary>
public sealed class SlipCorrectionInput
{
    /// <summary>画面を開いた時点の行バージョン。</summary>
    public string RowVersion { get; set; } = string.Empty;

    /// <summary>訂正する明細。</summary>
    public List<SlipCorrectionLineInput> Lines { get; set; } = [];
}

/// <summary>訂正する明細1行分の入力。</summary>
public sealed class SlipCorrectionLineInput
{
    /// <summary>元の伝票の行番号。</summary>
    public int LineNo { get; set; }

    /// <summary>訂正後の数量（0は行の削除）。</summary>
    [Display(Name = "数量")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [Range(typeof(decimal), "0", "999999", ErrorMessage = "{0}は{1}〜{2}で入力してください。")]
    public decimal? Quantity { get; set; }

    /// <summary>訂正後の単価。</summary>
    [Display(Name = "単価")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [Range(typeof(decimal), "0", "999999999", ErrorMessage = "{0}は{1}〜{2}で入力してください。")]
    public decimal? UnitPrice { get; set; }

    /// <summary>訂正後の金額。</summary>
    [Display(Name = "金額")]
    [Range(typeof(decimal), "-999999999", "999999999", ErrorMessage = "{0}は{1}〜{2}で入力してください。")]
    public decimal? Amount { get; set; }
}

/// <summary>出荷する明細1行分の入力。</summary>
public sealed class ShipLineInput
{
    /// <summary>受注の行番号。</summary>
    public int OrderLineNo { get; set; }

    /// <summary>出荷数量。</summary>
    [Display(Name = "出荷数量")]
    [Range(typeof(decimal), "0", "999999", ErrorMessage = "{0}は{1}〜{2}で入力してください。")]
    public decimal? Quantity { get; set; }

    /// <summary>出荷する単位の名称。空なら受注の単位。</summary>
    [Display(Name = "出荷の単位")]
    [StringLength(10, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? Unit { get; set; }

    /// <summary>返品の行で、在庫管理の商品を在庫に戻すか（true。既定）、戻さず廃棄するか（false）。</summary>
    [Display(Name = "返品の扱い")]
    public bool ReturnToStock { get; set; } = true;
}

/// <summary>
/// 出荷の画面に表示する受注の1行。受注数量は受注の単位、出荷済み・受注残は基準単位。
/// <see cref="UnitOptions"/> は出荷で選べる単位で、単価は受注の単価から換算した値。
/// </summary>
/// <param name="OrderLineNo">受注の行番号。</param>
/// <param name="ProductCode">商品コード。</param>
/// <param name="ProductName">品名。</param>
/// <param name="Unit">受注の単位。</param>
/// <param name="UnitPrice">受注の単価。</param>
/// <param name="OrderedQuantity">受注数量（受注の単位）。</param>
/// <param name="ShippedQuantity">出荷済の数量（基準単位）。</param>
/// <param name="RemainingQuantity">受注残（基準単位）。</param>
/// <param name="BaseUnit">基準単位。</param>
/// <param name="ConversionQuantity">換算数量。</param>
/// <param name="UnitOptions">出荷で選べる単位。</param>
/// <param name="IsTaxInclusive">受注の単価が税込か（出荷では変えられない）。</param>
/// <param name="IsStockReturn">在庫管理の商品の返品の行か（在庫に戻すか廃棄するかを選ぶ）。</param>
public sealed record ShipSourceLine(
    int OrderLineNo, string ProductCode, string ProductName, string Unit, decimal UnitPrice,
    decimal OrderedQuantity, decimal ShippedQuantity, decimal RemainingQuantity,
    string BaseUnit, decimal ConversionQuantity, IReadOnlyList<UnitOption> UnitOptions, bool IsTaxInclusive, bool IsStockReturn = false);

/// <summary>出荷の画面に表示する受注の内容。</summary>
/// <param name="OrderId">受注の Id。</param>
/// <param name="OrderNumber">受注番号。</param>
/// <param name="OrderDate">受注日。</param>
/// <param name="CustomerCode">得意先コード。</param>
/// <param name="CustomerName">得意先名。</param>
/// <param name="DeliveryName">納入先名。</param>
/// <param name="RecognitionBasis">売上の計上基準。</param>
/// <param name="Lines">出荷できる明細。</param>
/// <param name="CustomerId">得意先の Id。</param>
/// <param name="RequestedDeliveryDate">希望納期。</param>
/// <param name="HasStockLines">在庫管理の商品の明細があるか（あれば、出荷元の倉庫を選ぶ）。</param>
public sealed record ShipSource(
    int OrderId, string OrderNumber, DateOnly OrderDate, string CustomerCode, string CustomerName,
    string? DeliveryName, RevenueRecognitionBasis RecognitionBasis, IReadOnlyList<ShipSourceLine> Lines, int CustomerId,
    DateOnly? RequestedDeliveryDate, bool HasStockLines = false);

/// <summary>出荷・売上伝票の検索条件。</summary>
/// <param name="SlipNumber">伝票番号（部分一致）。</param>
/// <param name="OrderNumber">受注番号（部分一致）。</param>
/// <param name="CustomerCode">得意先コード。</param>
/// <param name="Status">状態。</param>
/// <param name="From">出荷日の開始。</param>
/// <param name="To">出荷日の終了。</param>
/// <param name="Page">ページ番号。</param>
public sealed record SalesSlipSearch(
    string? SlipNumber = null, string? OrderNumber = null, string? CustomerCode = null, SalesSlipStatus? Status = null,
    DateOnly? From = null, DateOnly? To = null, int Page = 1);

/// <summary>出荷・売上伝票の一覧の1行。</summary>
/// <param name="Id">伝票の Id。</param>
/// <param name="SlipNumber">伝票番号。</param>
/// <param name="OrderNumber">受注番号。</param>
/// <param name="ShipmentDate">出荷日。</param>
/// <param name="SalesDate">売上日。</param>
/// <param name="CustomerName">得意先名。</param>
/// <param name="AmountExcludingTax">税抜の合計。</param>
/// <param name="TaxAmount">消費税額。</param>
/// <param name="Status">状態。</param>
/// <param name="IsReversal">赤伝か。</param>
public sealed record SalesSlipListItem(
    int Id, string SlipNumber, string? OrderNumber, DateOnly ShipmentDate, DateOnly? SalesDate, string CustomerName,
    decimal AmountExcludingTax, decimal TaxAmount, SalesSlipStatus Status, bool IsReversal);

/// <summary>仕訳の1行の表示内容。</summary>
/// <param name="AccountCode">勘定科目コード。</param>
/// <param name="AccountName">勘定科目名。</param>
/// <param name="SubledgerName">補助の名称（売掛金は得意先、買掛金は仕入先。補助がなければ null）。</param>
/// <param name="Debit">借方の金額。</param>
/// <param name="Credit">貸方の金額。</param>
public sealed record JournalLineView(string AccountCode, string AccountName, string? SubledgerName, decimal Debit, decimal Credit);

/// <summary>仕訳の表示内容。</summary>
/// <param name="SourceType">仕訳の種別。</param>
/// <param name="EntryNumber">仕訳番号。</param>
/// <param name="EntryDate">日付。</param>
/// <param name="Description">摘要。</param>
/// <param name="Lines">仕訳の行。</param>
public sealed record JournalView(
    JournalSourceType SourceType, string EntryNumber, DateOnly EntryDate, string Description, IReadOnlyList<JournalLineView> Lines);

/// <summary>伝票への参照。</summary>
/// <param name="Id">伝票の Id。</param>
/// <param name="SlipNumber">伝票番号。</param>
public sealed record SlipReference(int Id, string SlipNumber);

/// <summary>出荷・売上伝票の詳細。</summary>
/// <param name="Slip">伝票。</param>
/// <param name="OrderId">受注の Id。</param>
/// <param name="OrderNumber">受注番号。</param>
/// <param name="CustomerCode">得意先コード。</param>
/// <param name="CustomerName">得意先名。</param>
/// <param name="BillingCustomerName">請求先名。</param>
/// <param name="StaffName">担当者名。</param>
/// <param name="DepartmentName">担当部署名。</param>
/// <param name="ProductCodes">商品 Id ごとの商品コード。</param>
/// <param name="ReversalOf">赤伝の場合の元の伝票。</param>
/// <param name="ReversedBy">取り消した赤伝。</param>
/// <param name="Journal">仕訳。</param>
/// <param name="RowVersion">行バージョン。</param>
public sealed record SalesSlipDetail(
    SalesSlip Slip, int? OrderId, string? OrderNumber, string CustomerCode, string CustomerName, string BillingCustomerName,
    string? StaffName, string? DepartmentName, IReadOnlyDictionary<int, string> ProductCodes,
    SlipReference? ReversalOf, SlipReference? ReversedBy, JournalView? Journal, string RowVersion)
{
    /// <summary>訂正後の伝票の場合の元の伝票。</summary>
    public SlipReference? CorrectionOf { get; init; }

    /// <summary>訂正した場合の訂正後の伝票。</summary>
    public SlipReference? CorrectedBy { get; init; }

    /// <summary>出荷元の倉庫（コード付き）。在庫管理品を出荷した伝票だけ。</summary>
    public string? WarehouseName { get; init; }

    /// <summary>売上原価の仕訳。原価が0の伝票・未計上の伝票は null。</summary>
    public JournalView? CostJournal { get; init; }

    /// <summary>入金予定日。請求書を発行済みなら請求書の日付、未請求なら見込み。決まらないときは null。</summary>
    public DateOnly? DueDate { get; init; }

    /// <summary>入金予定日が、発行済みの請求書で確定したものか（false は見込み）。</summary>
    public bool DueDateIsConfirmed { get; init; }

    /// <summary>請求書を発行済みの場合の請求番号。</summary>
    public string? InvoiceNumber { get; init; }

    /// <summary>入金予定日を出せない理由、または見込みの補足。</summary>
    public string? DueDateNote { get; init; }
}
