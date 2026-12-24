namespace BusinessCore.Application.Reports;

/// <summary>売上明細一覧の並び。</summary>
public enum SalesDetailSort
{
    /// <summary>売上日順（小計なし）。</summary>
    Date = 1,

    /// <summary>得意先別（得意先ごとに小計）。</summary>
    Customer = 2,

    /// <summary>商品別（商品ごとに小計）。</summary>
    Product = 3,

    /// <summary>得意先別・商品別（商品ごとの小計と、得意先ごとの小計）。</summary>
    CustomerProduct = 4,
}

/// <summary>売上明細一覧の明細1行。</summary>
/// <param name="SlipId">売上伝票の Id。</param>
/// <param name="Date">売上日。</param>
/// <param name="SlipNumber">伝票番号。</param>
/// <param name="LineNo">行番号。</param>
/// <param name="CustomerCode">得意先コード。</param>
/// <param name="CustomerName">得意先名（今のマスタの名称）。</param>
/// <param name="ProductCode">商品コード（品名を直接入力した行は空）。</param>
/// <param name="ProductName">品名（起票した時点）。</param>
/// <param name="Category">区分の名称（売上・返品・値引きなど。起票した時点）。</param>
/// <param name="Quantity">数量（伝票の単位。赤伝はマイナス）。調整の行は空。</param>
/// <param name="Unit">伝票の単位。</param>
/// <param name="UnitPrice">単価（行の基準の値。税込の行は税込）。調整の行は空。</param>
/// <param name="Amount">金額（税抜。赤伝や返品はマイナス。税込単価の行は、税込金額から消費税を除いた額）。</param>
/// <param name="TaxCategory">税区分の表示。</param>
/// <param name="Note">備考（赤伝、調整の元伝票番号、消費税のみの調整額、単価が税込の行）。</param>
/// <param name="IsTaxInclusive">単価が税込（内税）の行か。</param>
/// <param name="GrossAmount">税込金額（数量×単価。外税の行は税抜金額と同じ）。</param>
public sealed record SalesDetailLine(
    int SlipId, DateOnly Date, string SlipNumber, int LineNo, string CustomerCode, string CustomerName, string ProductCode,
    string ProductName, string Category, decimal? Quantity, string Unit, decimal? UnitPrice, decimal Amount, string TaxCategory, string Note,
    bool IsTaxInclusive = false, decimal GrossAmount = 0)
{
    /// <summary>得意先（「コード 名称」）。</summary>
    public string Customer => $"{CustomerCode} {CustomerName}";

    /// <summary>商品（「コード 品名」。商品コードのない行は品名だけ）。</summary>
    public string Product => ProductCode.Length == 0 ? ProductName : $"{ProductCode} {ProductName}";
}

/// <summary>売上明細一覧の小計・合計。</summary>
/// <param name="Count">明細の件数。</param>
/// <param name="Quantity">数量（基本単位）。商品や単位が複数のまとまりでは、足せないので null。</param>
/// <param name="QuantityUnit">数量の単位（基本単位の名称）。数量がないときは空。</param>
/// <param name="Amount">金額（税抜）。</param>
public sealed record SalesDetailTotals(int Count, decimal? Quantity, string QuantityUnit, decimal Amount);

/// <summary>売上明細一覧の1行分（明細の行、または小計の行）。</summary>
/// <param name="Line">明細。小計の行は null。</param>
/// <param name="Label">小計の見出し（「C0001 名称　小計」）。明細の行は空。</param>
/// <param name="Level">小計の段（1は内側、2は得意先別・商品別の外側の得意先の小計）。明細の行は0。</param>
/// <param name="Totals">小計。明細の行は null。</param>
public sealed record SalesDetailEntry(SalesDetailLine? Line, string Label, int Level, SalesDetailTotals? Totals)
{
    /// <summary>小計の行か。</summary>
    public bool IsSubtotal => Line is null;
}

/// <summary>売上明細一覧。</summary>
/// <param name="From">売上日の開始。</param>
/// <param name="To">売上日の終了。</param>
/// <param name="Conditions">指定した条件（帳票の見出しに出す）。指定がなければ空。</param>
/// <param name="Sort">並び。</param>
/// <param name="Entries">明細の行と小計の行（並べた順）。</param>
/// <param name="Total">合計。</param>
public sealed record SalesDetailListModel(
    DateOnly From, DateOnly To, string Conditions, SalesDetailSort Sort, IReadOnlyList<SalesDetailEntry> Entries, SalesDetailTotals Total)
{
    /// <summary>並びの名前（見出し）。</summary>
    /// <param name="sort">並び。</param>
    /// <returns>表示名。</returns>
    public static string SortName(SalesDetailSort sort) => sort switch
    {
        SalesDetailSort.Date => "売上日順",
        SalesDetailSort.Customer => "得意先別",
        SalesDetailSort.Product => "商品別",
        SalesDetailSort.CustomerProduct => "得意先別・商品別",
        _ => sort.ToString(),
    };

    /// <summary>行がないか。</summary>
    public bool IsEmpty => Entries.Count == 0;
}

/// <summary>売上明細一覧の PDF を作る。</summary>
public interface ISalesDetailListRenderer
{
    /// <summary>売上明細一覧を PDF にする。</summary>
    /// <param name="model">一覧の内容。</param>
    /// <returns>PDF のバイト列。</returns>
    byte[] Render(SalesDetailListModel model);
}
