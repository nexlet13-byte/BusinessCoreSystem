using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Inventory;

/// <summary>
/// 在庫の受払（在庫の変動の記録。受払簿のもと）。Id は登録の順を表す。
/// 在庫（<see cref="InventoryBalance"/>）は、これの合計と一致する。
/// </summary>
public class InventoryMovement : AuditableEntity
{
    /// <summary>伝票番号の最大文字数。</summary>
    public const int DocumentNumberMaxLength = 10;

    /// <summary>受払の日付。</summary>
    public DateOnly MovementDate { get; set; }

    /// <summary>商品の Id。</summary>
    public int ProductId { get; set; }

    /// <summary>倉庫の Id。</summary>
    public int WarehouseId { get; set; }

    /// <summary>ロットの Id（ロットなしは 0）。</summary>
    public int LotId { get; set; }

    /// <summary>受払の種類。</summary>
    public InventoryMovementKind Kind { get; set; }

    /// <summary>数量（基準単位。入庫はプラス、払出はマイナス）。</summary>
    public decimal Quantity { get; set; }

    /// <summary>評価額（円。入庫はプラス、払出はマイナス）。</summary>
    public decimal Amount { get; set; }

    /// <summary>元になった伝票の番号。</summary>
    public string DocumentNumber { get; set; } = string.Empty;

    /// <summary>元になった伝票の行番号。</summary>
    public int LineNo { get; set; }
}
