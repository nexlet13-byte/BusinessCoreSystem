using BusinessCore.Application.Lookup;
using System.ComponentModel.DataAnnotations;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;

namespace BusinessCore.Application.Sales;

/// <summary>出荷の登録の入力。</summary>
public sealed class SalesSlipInput
{
    /// <summary>登録画面ごとの送信番号。同じ番号の2回目の送信は、二重に登録しない。</summary>
    public Guid? SubmissionToken { get; set; }

    public int OrderId { get; set; }

    /// <summary>空欄なら当日（受注日より前なら受注日）。</summary>
    [Display(Name = "起票日")]
    [DataType(DataType.Date)]
    public DateOnly? IssueDate { get; set; }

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

    [Display(Name = "備考")]
    [StringLength(200, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? Note { get; set; }

    public List<ShipLineInput> Lines { get; set; } = [];

    /// <summary>手入力の消費税（計算単位が「伝票」の場合のみ）。</summary>
    public List<TaxAdjustmentInput> TaxAdjustments { get; set; } = [];

    /// <summary>受注の行バージョン。画面を開いた後に受注が変わっていたら登録しない。</summary>
    public string? OrderRowVersion { get; set; }
}

/// <summary>請求前の伝票の訂正の入力。</summary>
public sealed class SlipCorrectionInput
{
    public string RowVersion { get; set; } = string.Empty;

    public List<SlipCorrectionLineInput> Lines { get; set; } = [];
}

public sealed class SlipCorrectionLineInput
{
    public int LineNo { get; set; }

    [Display(Name = "数量")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [Range(typeof(decimal), "0", "999999", ErrorMessage = "{0}は{1}〜{2}で入力してください。")]
    public decimal? Quantity { get; set; }

    [Display(Name = "単価")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [Range(typeof(decimal), "0", "999999999", ErrorMessage = "{0}は{1}〜{2}で入力してください。")]
    public decimal? UnitPrice { get; set; }

    [Display(Name = "金額")]
    [Range(typeof(decimal), "-999999999", "999999999", ErrorMessage = "{0}は{1}〜{2}で入力してください。")]
    public decimal? Amount { get; set; }
}

public sealed class ShipLineInput
{
    public int OrderLineNo { get; set; }

    [Display(Name = "出荷数量")]
    [Range(typeof(decimal), "0", "999999", ErrorMessage = "{0}は{1}〜{2}で入力してください。")]
    public decimal? Quantity { get; set; }

    /// <summary>出荷する単位の名称。空なら受注の単位。</summary>
    [Display(Name = "出荷の単位")]
    [StringLength(10, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? Unit { get; set; }
}

/// <summary>
/// 出荷の画面に表示する受注の1行。受注数量は受注の単位、出荷済み・受注残は基準単位。
/// <see cref="UnitOptions"/> は出荷で選べる単位で、単価は受注の単価から換算した値。
/// </summary>
public sealed record ShipSourceLine(
    int OrderLineNo, string ProductCode, string ProductName, string Unit, decimal UnitPrice,
    decimal OrderedQuantity, decimal ShippedQuantity, decimal RemainingQuantity,
    string BaseUnit, decimal ConversionQuantity, IReadOnlyList<UnitOption> UnitOptions);

/// <summary>出荷の画面に表示する受注の内容。</summary>
public sealed record ShipSource(
    int OrderId, string OrderNumber, DateOnly OrderDate, string CustomerCode, string CustomerName,
    string? DeliveryName, RevenueRecognitionBasis RecognitionBasis, IReadOnlyList<ShipSourceLine> Lines, int CustomerId,
    DateOnly? RequestedDeliveryDate);

public sealed record SalesSlipSearch(
    string? SlipNumber = null, string? OrderNumber = null, string? CustomerCode = null, SalesSlipStatus? Status = null,
    DateOnly? From = null, DateOnly? To = null, int Page = 1);

public sealed record SalesSlipListItem(
    int Id, string SlipNumber, string? OrderNumber, DateOnly ShipmentDate, DateOnly? SalesDate, string CustomerName,
    decimal AmountExcludingTax, decimal TaxAmount, SalesSlipStatus Status, bool IsReversal);

public sealed record JournalLineView(string AccountCode, string AccountName, string? CustomerName, decimal Debit, decimal Credit);

public sealed record JournalView(
    string EntryNumber, DateOnly EntryDate, string Description, IReadOnlyList<JournalLineView> Lines);

public sealed record SlipReference(int Id, string SlipNumber);

public sealed record SalesSlipDetail(
    SalesSlip Slip, int? OrderId, string? OrderNumber, string CustomerCode, string CustomerName, string BillingCustomerName,
    string? StaffName, string? DepartmentName, IReadOnlyDictionary<int, string> ProductCodes,
    SlipReference? ReversalOf, SlipReference? ReversedBy, JournalView? Journal, string RowVersion)
{
    /// <summary>訂正後の伝票の場合の元の伝票。</summary>
    public SlipReference? CorrectionOf { get; init; }

    /// <summary>訂正した場合の訂正後の伝票。</summary>
    public SlipReference? CorrectedBy { get; init; }
}
