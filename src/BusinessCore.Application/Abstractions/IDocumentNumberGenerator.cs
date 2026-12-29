namespace BusinessCore.Application.Abstractions;

/// <summary>伝票の種類。</summary>
public enum DocumentType
{
    /// <summary>受注。</summary>
    SalesOrder,
    /// <summary>出荷・売上伝票。</summary>
    SalesSlip,
    /// <summary>仕訳。</summary>
    Journal,
    /// <summary>請求書。</summary>
    Invoice,
    /// <summary>入金。</summary>
    Receipt,
    /// <summary>開始在庫。</summary>
    InventoryOpening,
    /// <summary>発注。</summary>
    PurchaseOrder,
    /// <summary>入荷。</summary>
    Receiving,
    /// <summary>仕入先の請求書（仕入）。</summary>
    SupplierInvoice,
    /// <summary>仕入返品。</summary>
    PurchaseReturn,
}

/// <summary>
/// 伝票番号の採番。同時に登録しても重複しないように、データベースの SEQUENCE を使う。
/// 登録に失敗した場合は欠番になる（番号は再利用しない）。
/// </summary>
public interface IDocumentNumberGenerator
{
    /// <summary>次の伝票番号を採番する。</summary>
    /// <param name="type">伝票の種類。</param>
    /// <param name="cancellationToken">キャンセル通知。</param>
    /// <returns>伝票番号。</returns>
    Task<string> NextAsync(DocumentType type, CancellationToken cancellationToken = default);
}
