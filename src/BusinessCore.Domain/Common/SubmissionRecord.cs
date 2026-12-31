namespace BusinessCore.Domain.Common;

/// <summary>二重登録を防ぐ対象の種類。</summary>
public enum SubmissionKind
{
    /// <summary>受注の登録。</summary>
    SalesOrder = 1,
    /// <summary>出荷・売上伝票の登録。</summary>
    SalesSlip = 2,
    /// <summary>入金の登録。</summary>
    Receipt = 3,
    /// <summary>開始在庫の登録。</summary>
    InventoryOpening = 4,
    /// <summary>発注の登録。</summary>
    PurchaseOrder = 5,
    /// <summary>入荷の登録。</summary>
    Receiving = 6,
    /// <summary>仕入先の請求書（仕入の確定）の登録。</summary>
    SupplierInvoice = 7,
    /// <summary>仕入返品。</summary>
    PurchaseReturn = 8,
}

/// <summary>
/// 登録の送信の記録。登録画面を開くたびに発行する送信番号を、伝票と同じ保存で記録する。
/// 同じ送信番号の2回目の送信は、登録せずに、登録済みの伝票を返す（二重登録の防止）。
/// </summary>
public class SubmissionRecord : AuditableEntity
{
    /// <summary>登録画面ごとに発行する送信番号。</summary>
    public Guid Token { get; set; }

    /// <summary>登録した伝票の種類。</summary>
    public SubmissionKind Kind { get; set; }

    /// <summary>登録した伝票の番号。</summary>
    public string DocumentNumber { get; set; } = string.Empty;
}
