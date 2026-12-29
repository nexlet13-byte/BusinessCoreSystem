using System.ComponentModel.DataAnnotations;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Sales;

/// <summary>出荷・売上伝票の状態。</summary>
public enum SalesSlipStatus
{
    /// <summary>出荷したが、検収されていないので売上は未計上（検収基準）。</summary>
    [Display(Name = "未検収")]
    AwaitingAcceptance = 1,

    /// <summary>売上を計上した。</summary>
    [Display(Name = "売上計上")]
    Posted = 2,

    /// <summary>計上後に赤伝で打ち消した。</summary>
    [Display(Name = "赤伝取消")]
    Reversed = 3,

    /// <summary>計上前に出荷を取り消した。</summary>
    [Display(Name = "出荷取消")]
    Cancelled = 9,
}

/// <summary>訂正後の明細（元の伝票の行番号ごと）。数量0は行の削除。調整の行は <paramref name="Amount"/> だけを使う。</summary>
/// <param name="LineNo">元の伝票の行番号。</param>
/// <param name="Quantity">訂正後の数量（0は行の削除）。</param>
/// <param name="UnitPrice">訂正後の単価。</param>
/// <param name="Amount">直接指定する金額（指定しない場合は null）。</param>
public sealed record SlipLineCorrection(int LineNo, decimal Quantity, decimal UnitPrice, decimal? Amount = null);

/// <summary>
/// 出荷・売上伝票。受注を何回かに分けて出荷できる（1回の出荷が1枚）。
/// 売上は、出荷基準なら出荷日、検収基準なら検収日に計上する。
/// 状態（このファイル）、作成（Creation）、消費税（Tax）、状態の変化（Lifecycle）のファイルに分けている。
/// </summary>
public partial class SalesSlip : AuditableEntity
{
    /// <summary>伝票番号。</summary>
    public string SlipNumber { get; private set; } = string.Empty;

    /// <summary>出荷元の受注。直接売上は null。</summary>
    public int? SalesOrderId { get; private set; }

    /// <summary>得意先の Id。</summary>
    public int CustomerId { get; private set; }

    /// <summary>請求先（出荷した時点。請求先がなければ得意先自身）。売掛金の相手先。</summary>
    public int BillingCustomerId { get; private set; }

    /// <summary>出荷日。</summary>
    public DateOnly ShipmentDate { get; private set; }

    /// <summary>起票日（伝票を起こした日）。</summary>
    public DateOnly IssueDate { get; private set; }

    /// <summary>納品日。</summary>
    public DateOnly DeliveryDate { get; private set; }

    /// <summary>請求日。締日以前の請求日の伝票が、その締めの対象になる。未計上で指定がなければ null。</summary>
    public DateOnly? BillingDate { get; private set; }

    /// <summary>現金売りか。現金の得意先の売上は、請求日を付けず（請求の対象にならない）、同時に現金の入金を登録する。</summary>
    public bool IsCashSale { get; private set; }

    /// <summary>計上基準で決まる売上の日付（検収基準は検収の登録で決まるので、出荷日を使う）。</summary>
    public DateOnly PlannedSalesDate => RecognitionBasis switch
    {
        RevenueRecognitionBasis.SalesDate => IssueDate,
        RevenueRecognitionBasis.Delivery => DeliveryDate,
        _ => ShipmentDate,
    };

    /// <summary>請求日を変えられるか（計上済みで未請求の、赤伝でも赤伝で取り消した元の伝票でもないもの）。</summary>
    public bool CanChangeBillingDate
        => Status == SalesSlipStatus.Posted && !IsReversal && !IsCashSale && SalesDate is not null && InvoiceId is null && Invoice is null;

    /// <summary>売上の計上日。未計上は null。</summary>
    public DateOnly? SalesDate { get; private set; }

    /// <summary>売上の計上基準。</summary>
    public RevenueRecognitionBasis RecognitionBasis { get; private set; }

    /// <summary>伝票の状態。</summary>
    public SalesSlipStatus Status { get; private set; }

    /// <summary>赤伝の場合、打ち消した元の伝票。</summary>
    public int? ReversalOfId { get; private set; }

    /// <summary>赤伝かどうか。</summary>
    public bool IsReversal => ReversalOfId is not null;

    /// <summary>訂正後の伝票の場合、訂正した元の伝票。</summary>
    public int? CorrectionOfId { get; private set; }

    // 受注した時点の設定を引き継ぐ。
    /// <summary>消費税の端数処理をする単位。</summary>
    public TaxCalculationUnit TaxUnit { get; private set; }

    /// <summary>消費税の端数処理。</summary>
    public RoundingMode TaxRounding { get; private set; }

    /// <summary>金額の端数処理。</summary>
    public RoundingMode AmountRounding { get; private set; }

    /// <summary>輸出免税の取引か。登録した時点の値（出荷は受注の値）。</summary>
    public bool IsExportTrade { get; private set; }

    /// <summary>この伝票の計算に使う設定。</summary>
    public TradeSettings Settings => new(TaxUnit, TaxRounding, AmountRounding);

    /// <summary>担当者（社員）の Id。</summary>
    public int? StaffEmployeeId { get; private set; }

    /// <summary>担当者の部署の Id。</summary>
    public int? DepartmentId { get; private set; }

    /// <summary>納入先名（null は得意先に納める）。</summary>
    public string? DeliveryName { get; private set; }

    /// <summary>納入先の郵便番号。</summary>
    public string? DeliveryPostalCode { get; private set; }

    /// <summary>納入先の住所。</summary>
    public string? DeliveryAddress { get; private set; }

    /// <summary>納入先の電話番号。</summary>
    public string? DeliveryPhone { get; private set; }

    /// <summary>備考。</summary>
    public string? Note { get; private set; }

    /// <summary>出荷した時点の、納品書に印字するマスタの内容（JSON）。</summary>
    public string? PrintSnapshot { get; private set; }

    /// <summary>納品書に印字するマスタの内容を残す。</summary>
    /// <param name="snapshot">印字する内容（JSON）。</param>
    public void RecordPrintSnapshot(string? snapshot) => PrintSnapshot = snapshot;

    /// <summary>税抜の合計金額。</summary>
    public decimal AmountExcludingTax { get; private set; }

    /// <summary>消費税額の合計。</summary>
    public decimal TaxAmount { get; private set; }

    /// <summary>税込の合計金額。</summary>
    public decimal AmountIncludingTax => AmountExcludingTax + TaxAmount;

    /// <summary>この伝票を請求した請求書。未請求は null。</summary>
    public Billing.Invoice? Invoice { get; internal set; }

    /// <summary>請求した請求書の Id。</summary>
    public int? InvoiceId { get; internal set; }

    /// <summary>売上の仕訳。未計上は null。</summary>
    public JournalEntry? JournalEntry { get; private set; }

    /// <summary>売上の仕訳の Id。</summary>
    public int? JournalEntryId { get; private set; }

    /// <summary>出荷元の倉庫の Id。在庫管理品を出荷した伝票だけ。</summary>
    public int? WarehouseId { get; private set; }

    /// <summary>売上原価の仕訳（売上の仕訳とは別）。在庫管理品の原価が0より大きい、計上済みの伝票だけ。</summary>
    public JournalEntry? CostJournalEntry { get; private set; }

    /// <summary>売上原価の仕訳の Id。</summary>
    public int? CostJournalEntryId { get; private set; }

    /// <summary>
    /// 在庫の払出原価の合計（赤伝はマイナス。在庫に戻した返品の分は引く）。サンプルの原価を含む。在庫を動かした行がなければ 0。
    /// </summary>
    public decimal StockCostAmount => Lines.Where(l => l.CostKind == SalesLineCostKind.StockIssue).Sum(l => l.CostAmount ?? 0);

    /// <summary>在庫の払出原価のうち、サンプル（無償）の行の分（見本品費にする分）。</summary>
    public decimal SampleCostAmount
        => Lines.Where(l => l.CostKind == SalesLineCostKind.StockIssue && l.Behavior == LineBehavior.Sample).Sum(l => l.CostAmount ?? 0);

    /// <summary>伝票の明細。</summary>
    public List<SalesSlipLine> Lines { get; private set; } = [];

    /// <summary>税率ごとの金額と消費税。</summary>
    public List<SalesSlipTax> Taxes { get; private set; } = [];
}
