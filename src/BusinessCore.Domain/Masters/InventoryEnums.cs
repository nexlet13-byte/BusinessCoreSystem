namespace BusinessCore.Domain.Masters;

/// <summary>商品の在庫区分（在庫をどの単位で管理するか）。値は DB に保存するので変更しない。</summary>
public enum InventoryControl
{
    /// <summary>管理しない（在庫を持たない商品。経費・サービスなど）。</summary>
    None = 1,

    /// <summary>商品×倉庫で数量を管理する。評価方法は移動平均法。</summary>
    ByWarehouse = 2,

    /// <summary>ロットごとに管理する（現在は選べない）。</summary>
    ByLot = 3,
}

/// <summary>在庫の評価方法。値は DB に保存するので変更しない。</summary>
public enum InventoryValuation
{
    /// <summary>移動平均法。</summary>
    MovingAverage = 1,

    /// <summary>先入先出法（現在は選べない）。</summary>
    Fifo = 2,
}

/// <summary>商品の原価単価の更新方法。値は DB に保存するので変更しない。</summary>
public enum CostUpdateMethod
{
    /// <summary>固定（マスタの値のまま。仕入で更新しない）。</summary>
    Fixed = 1,

    /// <summary>最終仕入（直近の仕入単価に更新する）。</summary>
    LastPurchase = 2,

    /// <summary>移動平均（在庫の評価単価に合わせる）。</summary>
    MovingAverage = 3,

    /// <summary>先入先出（現在は選べない）。</summary>
    Fifo = 4,
}
