using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Sales;

/// <summary>出荷・売上伝票の明細。内容は出荷した受注明細の写し。赤伝は数量と金額がマイナス。</summary>
public class SalesSlipLine
{
    /// <summary>主キー。</summary>
    public int Id { get; set; }

    /// <summary>出荷・売上伝票の Id。</summary>
    public int SalesSlipId { get; set; }

    /// <summary>行番号。</summary>
    public int LineNo { get; set; }

    /// <summary>出荷元の受注の行番号。</summary>
    public int OrderLineNo { get; set; }

    /// <summary>商品の Id（品名を直接入力した行は null）。</summary>
    public int? ProductId { get; set; }

    /// <summary>区分の名称（起票した時点）。</summary>
    public string CategoryName { get; set; } = "売上";

    /// <summary>金額を数量×単価から直接変えた。</summary>
    public bool IsAmountOverridden { get; set; }

    /// <summary>区分の扱い。</summary>
    public LineBehavior Behavior { get; set; } = LineBehavior.Normal;

    /// <summary>品名（起票した時点）。</summary>
    public string ProductName { get; set; } = string.Empty;

    /// <summary>出荷した単位。数量と単価はこの単位。</summary>
    public string Unit { get; set; } = string.Empty;

    /// <summary>基準単位の名称。</summary>
    public string BaseUnit { get; set; } = string.Empty;

    /// <summary>換算数量。伝票の単位1つが、基準単位いくつか。</summary>
    public decimal ConversionQuantity { get; set; } = 1;

    /// <summary>数量。赤伝はマイナス。</summary>
    public decimal Quantity { get; set; }

    /// <summary>基準単位での数量。赤伝はマイナス。</summary>
    public decimal BaseQuantity => Quantity * ConversionQuantity;

    /// <summary>単価（税抜）。</summary>
    public decimal UnitPrice { get; set; }

    /// <summary>消費税の税区分。</summary>
    public TaxCategory TaxCategory { get; set; }

    /// <summary>税抜金額（円）。</summary>
    public decimal Amount { get; set; }

    /// <summary>消費税調整の行で、直接加減する消費税（円）。ほかの行は0。</summary>
    public decimal TaxDelta { get; set; }

    /// <summary>調整の行で、調整する元の伝票番号。</summary>
    public string? RelatedSlipNumber { get; set; }
}

/// <summary>伝票の税率ごとの金額と消費税。計上した時点の値を保存し、後から計算し直さない。</summary>
public class SalesSlipTax
{
    /// <summary>主キー。</summary>
    public int Id { get; set; }

    /// <summary>出荷・売上伝票の Id。</summary>
    public int SalesSlipId { get; set; }

    /// <summary>税区分。</summary>
    public TaxCategory TaxCategory { get; set; }

    /// <summary>税率（0.10 は10%）。</summary>
    public decimal TaxRate { get; set; }

    /// <summary>この税率の税抜金額。</summary>
    public decimal AmountExcludingTax { get; set; }

    /// <summary>この税率の消費税額。</summary>
    public decimal TaxAmount { get; set; }

    /// <summary>手入力した消費税か（伝票単位のみ）。</summary>
    public bool IsAdjusted { get; set; }

    /// <summary><see cref="TaxAmount"/> のうち、消費税調整の行で加減した額。</summary>
    public decimal AdjustmentAmount { get; set; }
}
