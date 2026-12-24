using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Sales;

/// <summary>受注明細。</summary>
public class SalesOrderLine
{
    /// <summary>主キー。</summary>
    public int Id { get; set; }

    /// <summary>受注の Id。</summary>
    public int SalesOrderId { get; set; }

    /// <summary>行番号。</summary>
    public int LineNo { get; set; }

    /// <summary>商品。品名を入力した行（値引き、送料、諸口など）は null。</summary>
    public int? ProductId { get; private set; }

    /// <summary>区分の名称（受注した時点）。</summary>
    public string CategoryName { get; private set; } = "受注";

    /// <summary>区分の扱い。</summary>
    public LineBehavior Behavior { get; private set; } = LineBehavior.Normal;

    /// <summary>失注にした数量（基準単位）。</summary>
    public decimal LostQuantity { get; internal set; }

    /// <summary>品名（受注した時点）。</summary>
    public string ProductName { get; private set; } = string.Empty;

    /// <summary>受注した単位（ケースなど）。数量と単価はこの単位。</summary>
    public string Unit { get; private set; } = string.Empty;

    /// <summary>基準単位の名称（受注した時点）。</summary>
    public string BaseUnit { get; private set; } = string.Empty;

    /// <summary>換算数量。受注した単位1つが、基準単位いくつか。</summary>
    public decimal ConversionQuantity { get; private set; } = 1;

    /// <summary>受注した単位での数量。</summary>
    public decimal Quantity { get; private set; }

    /// <summary>基準単位での受注数量。</summary>
    public decimal BaseQuantity => Quantity * ConversionQuantity;

    /// <summary>単価。<see cref="IsTaxInclusive"/> が false なら税抜、true なら税込。</summary>
    public decimal UnitPrice { get; private set; }

    /// <summary>単価が税込（内税）か。false なら税抜（外税）。</summary>
    public bool IsTaxInclusive { get; private set; }

    /// <summary>消費税の税区分。</summary>
    public TaxCategory TaxCategory { get; private set; }

    /// <summary>金額（円）。数量×単価のまま。外税の行は税抜金額、内税の行は税込金額。</summary>
    public decimal Amount { get; private set; }

    /// <summary>税抜金額（円）。外税の行は <see cref="Amount"/> と同じ。内税の行は、受注の税の計算に合わせて決め直す。</summary>
    public decimal NetAmount { get; internal set; }

    /// <summary>金額を数量×単価から直接変えた。</summary>
    public bool IsAmountOverridden { get; private set; }

    /// <summary>出荷済みの数量（基準単位）。</summary>
    public decimal ShippedQuantity { get; set; }

    /// <summary>受注残（基準単位）。端数が出ないよう、基準単位で正確に持つ。</summary>
    public decimal RemainingQuantity => BaseQuantity - ShippedQuantity - LostQuantity;

    /// <summary>明細の金額。数量×単価の1円未満は、得意先または会社の設定で端数処理する。</summary>
    /// <param name="quantity">数量。</param>
    /// <param name="unitPrice">単価。</param>
    /// <param name="rounding">端数処理方法。</param>
    /// <param name="behavior">区分の扱い。</param>
    /// <returns>符号を区分に合わせた明細の金額。</returns>
    public static decimal CalculateAmount(
        decimal quantity, decimal unitPrice, RoundingMode rounding, LineBehavior behavior = LineBehavior.Normal)
        => AmountOf(quantity, unitPrice, rounding, behavior, overridden: null);

    /// <summary>
    /// 明細の金額。<paramref name="overridden"/> を指定すると、数量×単価の代わりにその金額にする。
    /// 値引き・返品・割戻しは、プラスで指定した値をマイナスにする。サンプルは常に0円。
    /// </summary>
    /// <param name="quantity">数量。</param>
    /// <param name="unitPrice">単価。</param>
    /// <param name="rounding">端数処理方法。</param>
    /// <param name="behavior">区分の扱い。</param>
    /// <param name="overridden">直接指定する金額（指定しない場合は null）。</param>
    /// <returns>明細の金額。</returns>
    public static decimal AmountOf(
        decimal quantity, decimal unitPrice, RoundingMode rounding, LineBehavior behavior, decimal? overridden)
    {
        if (behavior == LineBehavior.Sample)
        {
            return 0;
        }

        var amount = overridden ?? Rounding.ToYen(quantity * unitPrice, rounding);
        return behavior.IsNegative() ? -amount : amount;
    }

    /// <summary>基準単位の数量に対する金額。受注の単価を基準単位あたりに直して掛け、最後に1回だけ端数処理する。</summary>
    /// <param name="baseQuantity">基準単位の数量。</param>
    /// <param name="rounding">端数処理方法。</param>
    /// <returns>金額。</returns>
    public decimal AmountOfBaseQuantity(decimal baseQuantity, RoundingMode rounding)
    {
        if (Behavior == LineBehavior.Sample)
        {
            return 0;
        }

        // 先に掛けてから割る（単価を先に割ると、1/3 のような割り切れない値の丸めで、全量でも金額が合わなくなる）。
        var amount = Rounding.ToYen(baseQuantity * UnitPrice / ConversionQuantity, rounding);
        return Behavior.IsNegative() ? -amount : amount;
    }

    /// <summary>入力内容を明細に反映して、金額を計算する。</summary>
    /// <param name="spec">入力された明細の内容。</param>
    /// <param name="rounding">金額の端数処理方法。</param>
    internal void Apply(SalesOrderLineSpec spec, RoundingMode rounding)
    {
        ProductId = spec.ProductId;
        ProductName = spec.ProductName;
        Unit = spec.Unit;
        BaseUnit = spec.BaseUnit ?? spec.Unit;
        ConversionQuantity = spec.ConversionQuantity;
        Quantity = spec.Quantity;
        UnitPrice = spec.UnitPrice;
        IsTaxInclusive = spec.IsTaxInclusive;
        TaxCategory = spec.TaxCategory;
        Behavior = spec.Behavior;
        CategoryName = spec.CategoryName;
        Amount = AmountOf(spec.Quantity, spec.UnitPrice, rounding, spec.Behavior, spec.Amount);
        NetAmount = Amount;
        IsAmountOverridden = Amount != CalculateAmount(spec.Quantity, spec.UnitPrice, rounding, spec.Behavior);
    }
}
