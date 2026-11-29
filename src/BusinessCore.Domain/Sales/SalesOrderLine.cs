using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Sales;

/// <summary>受注明細。</summary>
public class SalesOrderLine
{
    public int Id { get; set; }

    public int SalesOrderId { get; set; }

    public int LineNo { get; set; }

    public int ProductId { get; private set; }

    public string ProductName { get; private set; } = string.Empty;

    public string Unit { get; private set; } = string.Empty;

    public decimal Quantity { get; private set; }

    public decimal UnitPrice { get; private set; }

    public TaxCategory TaxCategory { get; private set; }

    /// <summary>税抜金額（円）。</summary>
    public decimal Amount { get; private set; }

    public decimal ShippedQuantity { get; set; }

    /// <summary>受注残。</summary>
    public decimal RemainingQuantity => Quantity - ShippedQuantity;

    /// <summary>明細の金額。数量×単価の1円未満は切り捨てる。</summary>
    public static decimal CalculateAmount(decimal quantity, decimal unitPrice)
        => Rounding.ToYen(quantity * unitPrice, RoundingMode.Floor);

    internal void Apply(SalesOrderLineSpec spec)
    {
        ProductId = spec.ProductId;
        ProductName = spec.ProductName;
        Unit = spec.Unit;
        Quantity = spec.Quantity;
        UnitPrice = spec.UnitPrice;
        TaxCategory = spec.TaxCategory;
        Amount = CalculateAmount(spec.Quantity, spec.UnitPrice);
    }
}
