using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Sales;

/// <summary>受注に手入力した消費税額（計算単位が「伝票」の得意先のみ）。</summary>
public class SalesOrderTaxAdjustment
{
    /// <summary>主キー。</summary>
    public int Id { get; set; }

    /// <summary>受注の Id。</summary>
    public int SalesOrderId { get; set; }

    /// <summary>消費税額を手入力した税区分。</summary>
    public TaxCategory TaxCategory { get; set; }

    /// <summary>手入力した消費税額。</summary>
    public decimal TaxAmount { get; set; }
}
