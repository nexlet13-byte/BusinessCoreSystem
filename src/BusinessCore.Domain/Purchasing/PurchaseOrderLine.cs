using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Purchasing;

/// <summary>発注明細。</summary>
public class PurchaseOrderLine
{
    /// <summary>主キー。</summary>
    public int Id { get; set; }

    /// <summary>発注の Id。</summary>
    public int PurchaseOrderId { get; set; }

    /// <summary>行番号。</summary>
    public int LineNo { get; set; }

    /// <summary>商品の Id。</summary>
    public int ProductId { get; private set; }

    /// <summary>品名（発注した時点）。</summary>
    public string ProductName { get; private set; } = string.Empty;

    /// <summary>発注した単位（ケースなど）。数量と単価はこの単位。</summary>
    public string Unit { get; private set; } = string.Empty;

    /// <summary>基準単位の名称（発注した時点）。</summary>
    public string BaseUnit { get; private set; } = string.Empty;

    /// <summary>換算数量。発注した単位1つが、基準単位いくつか。</summary>
    public decimal ConversionQuantity { get; private set; } = 1;

    /// <summary>発注した単位での数量。</summary>
    public decimal Quantity { get; private set; }

    /// <summary>基準単位での発注数量。</summary>
    public decimal BaseQuantity => Quantity * ConversionQuantity;

    /// <summary>
    /// 発注残（基準単位）。入荷した数量はまだ記録しないので、発注数量のまま
    /// （入荷を作るときに、入荷した数量と打ち切りの数量を引く）。
    /// </summary>
    public decimal RemainingQuantity => BaseQuantity;

    /// <summary>単価（税抜。発注した単位あたり）。</summary>
    public decimal UnitPrice { get; private set; }

    /// <summary>消費税の税区分。</summary>
    public TaxCategory TaxCategory { get; private set; }

    /// <summary>金額（税抜。円）。数量×単価の円未満を、発注した時点の設定で端数処理した値。</summary>
    public decimal Amount { get; private set; }

    /// <summary>入力内容を明細に反映して、金額を計算する。</summary>
    /// <param name="spec">入力された明細の内容。</param>
    /// <param name="rounding">金額の端数処理方法。</param>
    internal void Apply(PurchaseOrderLineSpec spec, RoundingMode rounding)
    {
        ProductId = spec.ProductId;
        ProductName = spec.ProductName;
        Unit = spec.Unit;
        BaseUnit = spec.BaseUnit;
        ConversionQuantity = spec.ConversionQuantity;
        Quantity = spec.Quantity;
        UnitPrice = spec.UnitPrice;
        TaxCategory = spec.TaxCategory;
        Amount = Rounding.ToYen(spec.Quantity * spec.UnitPrice, rounding);
    }
}
