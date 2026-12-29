using System.ComponentModel.DataAnnotations;

namespace BusinessCore.Domain.Inventory;

/// <summary>在庫の受払の種類。値は DB に保存するので変更しない。新しい業務を足すときは、ここに種類を足す。</summary>
public enum InventoryMovementKind
{
    /// <summary>開始在庫（前のシステムから引き継いだ在庫の登録）。</summary>
    [Display(Name = "開始在庫")]
    Opening = 1,

    /// <summary>開始在庫の取消（登録した数量と評価額を戻す）。</summary>
    [Display(Name = "開始在庫の取消")]
    OpeningCancel = 2,

    /// <summary>入荷（検品に合格した数量を、暫定の単価で在庫に入れる）。</summary>
    [Display(Name = "入荷")]
    Receiving = 3,

    /// <summary>入荷の取消（入れた数量と評価額をそのまま戻す）。</summary>
    [Display(Name = "入荷の取消")]
    ReceivingCancel = 4,

    /// <summary>出荷（売上伝票の在庫管理品の行。払出の原価は、評価方法で決まる）。</summary>
    [Display(Name = "出荷")]
    Shipment = 5,

    /// <summary>出荷の戻し（出荷の取消・赤伝・訂正で、出した数量を、出したときの原価のまま在庫に戻す）。</summary>
    [Display(Name = "出荷の戻し")]
    ShipmentReturn = 6,

    /// <summary>仕入返品（仕入先へ返した分を在庫から出す）。</summary>
    [Display(Name = "仕入返品")]
    PurchaseReturn = 7,

    /// <summary>仕入返品の取消（出した在庫を、出したときの評価額で戻す）。</summary>
    [Display(Name = "仕入返品の取消")]
    PurchaseReturnCancel = 8,
}
