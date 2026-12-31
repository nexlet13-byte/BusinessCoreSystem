using System.ComponentModel.DataAnnotations;

namespace BusinessCore.Domain.Accounting;

/// <summary>
/// 仕訳の種別（何の業務から作った仕訳か）。取消の赤仕訳は、元の仕訳と同じ種別になる。
/// 売掛金残高一覧表（<c>ReceivableBalanceService.AddJournalsAsync</c>）が、売掛金の仕訳を売上・開始残高などに分類するときに使う。新しい種類の仕訳を足すときは、ここに種別を足し、分類している箇所を見直す。
/// </summary>
public enum JournalSourceType
{
    /// <summary>売上（売上伝票と、赤伝・訂正の仕訳）。</summary>
    [Display(Name = "売上")]
    Sales = 1,

    /// <summary>入金（現金売りと同時の入金・払戻し、貸倒れの入金、入金の取消を含む）。</summary>
    [Display(Name = "入金")]
    Receipt = 2,

    /// <summary>締めで生じた消費税の調整（締めの取消を含む）。</summary>
    [Display(Name = "締めの調整")]
    ClosingAdjustment = 3,

    /// <summary>売掛金の開始残高（取消を含む）。</summary>
    [Display(Name = "開始残高")]
    OpeningBalance = 4,

    /// <summary>貸倒引当金の開始残高（取消を含む）。</summary>
    [Display(Name = "引当金の開始残高")]
    AllowanceOpeningBalance = 5,

    /// <summary>貸倒引当金の繰入・戻入（取消を含む）。</summary>
    [Display(Name = "引当金の繰入・戻入")]
    AllowanceProvision = 6,

    /// <summary>在庫の開始残高（開始在庫と、その取消）。</summary>
    [Display(Name = "開始在庫")]
    InventoryOpening = 7,

    /// <summary>入荷（暫定の仕入。入荷の取消を含む）。</summary>
    [Display(Name = "入荷")]
    Receiving = 8,

    /// <summary>売上原価（出荷した在庫の原価。売上の仕訳とは別。赤伝・訂正の戻しを含む）。</summary>
    [Display(Name = "売上原価")]
    SalesCost = 9,

    /// <summary>給与（勤怠システムから送られた給与の支給・会社負担・預り金の納付。取消を含む）。</summary>
    [Display(Name = "給与")]
    Payroll = 10,

    /// <summary>仕入（仕入先の請求書の確定。暫定との差の調整と、取消を含む）。</summary>
    [Display(Name = "仕入")]
    SupplierInvoice = 11,

    /// <summary>仕入返品（返品した分の買掛金・在庫・仮払消費税。取消を含む）。</summary>
    [Display(Name = "仕入返品")]
    PurchaseReturn = 12,
}
