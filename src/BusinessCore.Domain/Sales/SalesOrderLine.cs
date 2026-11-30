using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Sales;

/// <summary>受注明細。</summary>
public class SalesOrderLine
{
    public int Id { get; set; }

    public int SalesOrderId { get; set; }

    public int LineNo { get; set; }

    /// <summary>商品。品名を入力した行（値引き、送料、諸口など）は null。</summary>
    public int? ProductId { get; private set; }

    /// <summary>区分の名称（受注した時点）。</summary>
    public string CategoryName { get; private set; } = "受注";

    public LineBehavior Behavior { get; private set; } = LineBehavior.Normal;

    /// <summary>失注にした数量。</summary>
    public decimal LostQuantity { get; internal set; }

    public string ProductName { get; private set; } = string.Empty;

    public string Unit { get; private set; } = string.Empty;

    public decimal Quantity { get; private set; }

    public decimal UnitPrice { get; private set; }

    public TaxCategory TaxCategory { get; private set; }

    /// <summary>税抜金額（円）。</summary>
    public decimal Amount { get; private set; }

    public decimal ShippedQuantity { get; set; }

    /// <summary>受注残。</summary>
    public decimal RemainingQuantity => Quantity - ShippedQuantity - LostQuantity;

    /// <summary>明細の金額。数量×単価の1円未満は、得意先または会社の設定で端数処理する。</summary>
    public static decimal CalculateAmount(
        decimal quantity, decimal unitPrice, RoundingMode rounding, LineBehavior behavior = LineBehavior.Normal)
        => behavior switch
        {
            // サンプルは無償。値引きは数量と単価をプラスで入力し、金額をマイナスにする。
            LineBehavior.Sample => 0,
            LineBehavior.Discount => -Rounding.ToYen(quantity * unitPrice, rounding),
            _ => Rounding.ToYen(quantity * unitPrice, rounding),
        };

    internal void Apply(SalesOrderLineSpec spec, RoundingMode rounding)
    {
        ProductId = spec.ProductId;
        ProductName = spec.ProductName;
        Unit = spec.Unit;
        Quantity = spec.Quantity;
        UnitPrice = spec.UnitPrice;
        TaxCategory = spec.TaxCategory;
        Behavior = spec.Behavior;
        CategoryName = spec.CategoryName;
        Amount = CalculateAmount(spec.Quantity, spec.UnitPrice, rounding, spec.Behavior);
    }
}
