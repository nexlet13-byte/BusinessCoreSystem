using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Sales;

/// <summary>受注に手入力した消費税額（計算単位が「伝票」の得意先のみ）。</summary>
public class SalesOrderTaxAdjustment
{
    public int Id { get; set; }

    public int SalesOrderId { get; set; }

    public TaxCategory TaxCategory { get; set; }

    public decimal TaxAmount { get; set; }
}
