namespace BusinessCore.Domain.Inventory;

/// <summary>
/// 在庫の現在値（商品 × 倉庫 × ロットごとの数量と評価額）。受払の加算で保つ集計で、
/// 並行して更新されるため、行バージョンは持たない（<c>IInventoryLedger</c> が SQL で更新する）。
/// </summary>
public class InventoryBalance
{
    /// <summary>ロットを持たない在庫の <see cref="LotId"/>。</summary>
    public const int NoLot = 0;

    /// <summary>主キー。</summary>
    public int Id { get; set; }

    /// <summary>商品の Id。</summary>
    public int ProductId { get; set; }

    /// <summary>倉庫の Id。</summary>
    public int WarehouseId { get; set; }

    /// <summary>ロットの Id（ロットなしは 0）。</summary>
    public int LotId { get; set; }

    /// <summary>数量（基準単位）。</summary>
    public decimal Quantity { get; set; }

    /// <summary>評価額（円）。</summary>
    public decimal Amount { get; set; }
}
