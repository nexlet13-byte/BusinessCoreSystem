using BusinessCore.Domain.Common;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Masters;

/// <summary>商品マスタ。</summary>
public class Product : AuditableEntity, IActivatable
{
    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>単位マスタ（<see cref="UnitOfMeasure"/>）の Id。</summary>
    public int UnitId { get; set; }

    /// <summary>標準販売単価（税抜）。</summary>
    public decimal UnitPrice { get; set; }

    public TaxCategory TaxCategory { get; set; } = TaxCategory.Standard;

    public bool IsActive { get; set; } = true;
}
