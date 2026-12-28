using BusinessCore.Domain.Common;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Masters;

/// <summary>商品マスタ。</summary>
public class Product : AuditableEntity, IActivatable
{
    /// <summary>商品コード。</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>商品名。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>単位マスタ（<see cref="UnitOfMeasure"/>）の Id。</summary>
    public int UnitId { get; set; }

    /// <summary>
    /// 主要単位（単位マスタの Id）。受注・売上の入力で、この商品を選んだときに最初に選ばれる単位。
    /// 空なら基準単位。基準単位か、<see cref="ProductUnit"/> に登録した単位から選ぶ。
    /// </summary>
    public int? PrimaryUnitId { get; set; }

    /// <summary>
    /// 在庫単位（単位マスタの Id）。在庫一覧・受払簿で、最初に表示する単位。空なら基準単位。
    /// 在庫・受払の保存は、いつも基準単位。
    /// </summary>
    public int? StockUnitId { get; set; }

    /// <summary>標準販売単価。<see cref="IsPriceTaxInclusive"/> が true なら税込、そうでなければ税抜。</summary>
    public decimal UnitPrice { get; set; }

    /// <summary>単価（標準単価と、販売単位ごとの単価）が税込か。受注・売上の明細の「単価の基準」の初期値になる。標準・軽減の商品だけ true にできる。</summary>
    public bool IsPriceTaxInclusive { get; set; }

    /// <summary>消費税の税区分。</summary>
    public TaxCategory TaxCategory { get; set; } = TaxCategory.Standard;

    /// <summary>在庫区分。「管理しない」の商品は、発注・入荷の対象にしない。</summary>
    public InventoryControl InventoryControl { get; set; } = InventoryControl.None;

    /// <summary>在庫の評価方法。在庫を管理する商品だけ意味を持つ。</summary>
    public InventoryValuation InventoryValuation { get; set; } = InventoryValuation.MovingAverage;

    /// <summary>原価単価（基準単位あたり・税抜）。</summary>
    public decimal CostPrice { get; set; }

    /// <summary>原価単価の更新方法。在庫を管理しない商品は「固定」だけ。</summary>
    public CostUpdateMethod CostUpdateMethod { get; set; } = CostUpdateMethod.Fixed;

    /// <summary>原価単価の小数の桁数。</summary>
    public const int CostPriceDecimalPlaces = 3;

    /// <summary>原価単価の上限。</summary>
    public const decimal MaxCostPrice = 999_999_999m;

    /// <summary>在庫設定の組み合わせを確認する。保存の前に呼ぶ。選べるのは「管理しない」と「商品×倉庫（移動平均法）」だけ。</summary>
    public void ValidateInventorySettings()
    {
        if (InventoryControl is not (InventoryControl.None or InventoryControl.ByWarehouse))
        {
            throw new DomainException("在庫区分は「管理しない」か「商品×倉庫」を選択してください。");
        }

        if (InventoryValuation != InventoryValuation.MovingAverage)
        {
            throw new DomainException("在庫の評価方法は、移動平均法だけ選べます。");
        }

        if (!Enum.IsDefined(CostUpdateMethod) || CostUpdateMethod == CostUpdateMethod.Fifo)
        {
            throw new DomainException("原価単価の更新方法は、固定・最終仕入・移動平均から選択してください。");
        }

        if (InventoryControl == InventoryControl.None && CostUpdateMethod != CostUpdateMethod.Fixed)
        {
            throw new DomainException("在庫を管理しない商品の原価単価の更新方法は、「固定」だけ選べます。");
        }
    }

    /// <summary>主要単位・在庫単位が、この商品の単位（基準単位か追加の単位）の中にあるかを確認する。保存の前に呼ぶ。</summary>
    /// <param name="extraUnitIds">基準単位のほかに登録する単位の Id。</param>
    public void ValidateDefaultUnits(IReadOnlyCollection<int> extraUnitIds)
    {
        ArgumentNullException.ThrowIfNull(extraUnitIds);
        if (PrimaryUnitId is { } primary && primary != UnitId && !extraUnitIds.Contains(primary))
        {
            throw new DomainException("主要単位は、この商品の基準単位か、追加した単位から選んでください。");
        }

        if (StockUnitId is { } stock && stock != UnitId && !extraUnitIds.Contains(stock))
        {
            throw new DomainException("在庫単位は、この商品の基準単位か、追加した単位から選んでください。");
        }
    }

    /// <summary>有効かどうか。無効にした商品は、新しい伝票では選べない。</summary>
    public bool IsActive { get; set; } = true;
}
