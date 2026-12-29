using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Sales;

/// <summary>売上明細の原価の種類。値は DB に保存するので変更しない。</summary>
public enum SalesLineCostKind
{
    /// <summary>在庫の払出原価（在庫の評価方法で決まる。売上原価の仕訳と、赤伝の戻しに使う）。</summary>
    StockIssue = 1,
}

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

    /// <summary>単価。<see cref="IsTaxInclusive"/> が false なら税抜、true なら税込。</summary>
    public decimal UnitPrice { get; set; }

    /// <summary>単価が税込（内税）か。false なら税抜（外税）。消費税調整の行は false。</summary>
    public bool IsTaxInclusive { get; set; }

    /// <summary>消費税の税区分。</summary>
    public TaxCategory TaxCategory { get; set; }

    /// <summary>
    /// 原価（円）。在庫管理品の行は、出荷で払い出した在庫の評価額（赤伝はマイナス）。
    /// 在庫に戻した返品の行は、戻した評価額のマイナス（売上原価を減らす向き。赤伝はプラス）。原価のない行は null。
    /// </summary>
    public decimal? CostAmount { get; set; }

    /// <summary>原価の種類。原価のない行（在庫に戻さず廃棄した返品を含む）は null。</summary>
    public SalesLineCostKind? CostKind { get; set; }

    /// <summary>
    /// 訂正で作った明細の、訂正前の伝票での行番号（在庫の払出・戻しを、元の行と対応させるため。保存しない）。訂正で作った明細以外は null。
    /// </summary>
    public int? CorrectionSourceLineNo { get; internal set; }

    /// <summary>金額（円）。数量×単価のまま。外税の行は税抜金額、内税の行は税込金額。</summary>
    public decimal Amount { get; set; }

    /// <summary>
    /// 税抜金額（円）。外税の行は <see cref="Amount"/> と同じ。
    /// 内税の行は、税率ごとの合計が伝票の税抜金額に合うように、税を計算するたびに決め直す。
    /// </summary>
    public decimal NetAmount { get; set; }

    /// <summary>消費税調整の行で、直接加減する消費税（円）。ほかの行は0。</summary>
    public decimal TaxDelta { get; set; }

    /// <summary>調整の行で、調整する元の伝票番号。</summary>
    public string? RelatedSlipNumber { get; set; }

    /// <summary>
    /// 数量・単価・金額を除く、商品と区分と税区分の内容を写した、新しい明細を作る（訂正後の明細の土台）。
    /// 明細の項目を増やすときは、写す項目をここと <see cref="Negated"/> に足す。
    /// </summary>
    /// <param name="lineNo">新しい明細の行番号。</param>
    /// <returns>新しい明細。</returns>
    internal SalesSlipLine CopyIdentity(int lineNo) => new()
    {
        LineNo = lineNo,
        OrderLineNo = OrderLineNo,
        ProductId = ProductId,
        ProductName = ProductName,
        Unit = Unit,
        BaseUnit = BaseUnit,
        ConversionQuantity = ConversionQuantity,
        CategoryName = CategoryName,
        Behavior = Behavior,
        TaxCategory = TaxCategory,
        IsTaxInclusive = IsTaxInclusive,
        RelatedSlipNumber = RelatedSlipNumber,
    };

    /// <summary>数量・金額・消費税調整の額の符号を反転した、同じ行番号の明細を作る（赤伝の明細）。</summary>
    /// <returns>符号を反転した明細。</returns>
    internal SalesSlipLine Negated()
    {
        var line = CopyIdentity(LineNo);
        line.IsAmountOverridden = IsAmountOverridden;
        line.Quantity = -Quantity;
        line.UnitPrice = UnitPrice;
        line.Amount = -Amount;
        line.NetAmount = -NetAmount;
        line.TaxDelta = -TaxDelta;
        line.CostAmount = -CostAmount;
        line.CostKind = CostKind;
        return line;
    }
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

    /// <summary>この税率の税抜金額（N＝外税の明細の金額＋内税の明細の税込金額－内税の明細に含まれる消費税）。</summary>
    public decimal AmountExcludingTax { get; set; }

    /// <summary>この税率の内税（税込単価）の明細の金額の合計（G。税込）。内税の明細がなければ0。</summary>
    public decimal InclusiveAmount { get; set; }

    /// <summary>この税率の内税の明細に含まれる消費税額（Ti）。内税の明細がなければ0。</summary>
    public decimal IncludedTaxAmount { get; set; }

    /// <summary>この税率の外税（税抜単価）の明細の金額の合計（S＝N＋Ti－G）。</summary>
    public decimal ExclusiveAmount => AmountExcludingTax + IncludedTaxAmount - InclusiveAmount;

    /// <summary>この税率の消費税額。</summary>
    public decimal TaxAmount { get; set; }

    /// <summary>手入力した消費税か（伝票単位のみ）。</summary>
    public bool IsAdjusted { get; set; }

    /// <summary><see cref="TaxAmount"/> のうち、消費税調整の行で加減した額。</summary>
    public decimal AdjustmentAmount { get; set; }
}
