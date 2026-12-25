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

    /// <summary>標準販売単価。<see cref="IsPriceTaxInclusive"/> が true なら税込、そうでなければ税抜。</summary>
    public decimal UnitPrice { get; set; }

    /// <summary>単価（標準単価と、販売単位ごとの単価）が税込か。受注・売上の明細の「単価の基準」の初期値になる。標準・軽減の商品だけ true にできる。</summary>
    public bool IsPriceTaxInclusive { get; set; }

    /// <summary>消費税の税区分。</summary>
    public TaxCategory TaxCategory { get; set; } = TaxCategory.Standard;

    /// <summary>有効かどうか。無効にした商品は、新しい伝票では選べない。</summary>
    public bool IsActive { get; set; } = true;
}
