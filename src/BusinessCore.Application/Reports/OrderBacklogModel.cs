using BusinessCore.Application.Sales;

namespace BusinessCore.Application.Reports;

/// <summary>受注残一覧の並び。</summary>
public enum OrderBacklogSort
{
    /// <summary>受注日順（小計なし）。</summary>
    Date = 1,

    /// <summary>希望納期の順（小計なし。納期のない明細は最後）。</summary>
    Delivery = 2,

    /// <summary>得意先別（得意先ごとに小計）。</summary>
    Customer = 3,

    /// <summary>商品別（商品ごとに小計）。</summary>
    Product = 4,

    /// <summary>得意先別・商品別（商品ごとの小計と、得意先ごとの小計）。</summary>
    CustomerProduct = 5,
}

/// <summary>受注残一覧の明細1行（受注明細で、まだ受注残があるもの）。</summary>
/// <param name="OrderId">受注の Id。</param>
/// <param name="OrderDate">受注日。</param>
/// <param name="OrderNumber">受注番号。</param>
/// <param name="LineNo">行番号。</param>
/// <param name="CustomerCode">得意先コード。</param>
/// <param name="CustomerName">得意先名（今のマスタの名称）。</param>
/// <param name="ProductCode">商品コード（品名を直接入力した行は空）。</param>
/// <param name="ProductName">品名（受注した時点）。</param>
/// <param name="Category">区分の名称（受注した時点）。</param>
/// <param name="RequestedDate">希望納期（指定がなければ null）。</param>
/// <param name="OrderedQuantity">受注数量（基準単位）。</param>
/// <param name="ShippedQuantity">出荷済の数量（基準単位）。</param>
/// <param name="RemainingQuantity">受注残の数量（基準単位）。</param>
/// <param name="ConversionQuantity">換算数量（受注の単位1つが基準単位いくつか）。</param>
/// <param name="Unit">受注の単位。</param>
/// <param name="BaseUnit">基準単位の名称。</param>
/// <param name="UnitPrice">単価（行の基準の値。税込単価の行は税込。受注の単位あたり）。</param>
/// <param name="RemainingAmount">受注残の金額（値引きなどはマイナス）。税抜の行は税抜、単価が税込の行は税込（<paramref name="IsTaxInclusive"/>）。</param>
/// <param name="IsOverdue">希望納期を過ぎているか。</param>
/// <param name="IsTaxInclusive">単価が税込か（内税の行は残金額も税込）。</param>
public sealed record OrderBacklogLine(
    int OrderId, DateOnly OrderDate, string OrderNumber, int LineNo, string CustomerCode, string CustomerName, string ProductCode,
    string ProductName, string Category, DateOnly? RequestedDate, decimal OrderedQuantity, decimal ShippedQuantity, decimal RemainingQuantity,
    decimal ConversionQuantity, string Unit, string BaseUnit, decimal UnitPrice, decimal RemainingAmount, bool IsOverdue,
    bool IsTaxInclusive = false)
{
    /// <summary>得意先（「コード 名称」）。</summary>
    public string Customer => $"{CustomerCode} {CustomerName}";

    /// <summary>商品（「コード 品名」。商品コードのない行は品名だけ）。</summary>
    public string Product => ProductCode.Length == 0 ? ProductName : $"{ProductCode} {ProductName}";

    /// <summary>受注数量の表示（受注の単位。「1ケース14本」のように端数は基準単位）。</summary>
    public string OrderedText => Text(OrderedQuantity);

    /// <summary>出荷済の表示。</summary>
    public string ShippedText => Text(ShippedQuantity);

    /// <summary>受注残の表示。</summary>
    public string RemainingText => Text(RemainingQuantity);

    /// <summary>備考（納期超過の印、単価が税込の行の印）。</summary>
    public string Note => string.Join(" ", new[] { IsOverdue ? "納期超過" : null, IsTaxInclusive ? "内税（税込）" : null }.OfType<string>());

    /// <summary>基準単位の数量を、受注の単位の表示にする。換算数量が1のときは、数値に単位を付ける。</summary>
    /// <param name="baseQuantity">基準単位の数量。</param>
    /// <returns>表示する文字列。</returns>
    private string Text(decimal baseQuantity)
        => QuantityText.InUnits(baseQuantity, ConversionQuantity, Unit, BaseUnit) + (ConversionQuantity == 1 ? Unit : string.Empty);
}

/// <summary>受注残一覧の小計・合計。</summary>
/// <param name="Count">明細の件数。</param>
/// <param name="Quantity">受注残の数量（基本単位）。商品や単位が複数のまとまりでは、足せないので null。</param>
/// <param name="QuantityUnit">数量の単位（基本単位の名称）。数量がないときは空。</param>
/// <param name="Amount">単価が税抜の行の、受注残の金額の合計（税抜。値引きなどはマイナス）。</param>
/// <param name="InclusiveAmount">単価が税込（内税）の行の、受注残の金額の合計（税込）。税抜の金額と混ぜないよう、別に持つ。</param>
public sealed record OrderBacklogTotals(int Count, decimal? Quantity, string QuantityUnit, decimal Amount, decimal InclusiveAmount = 0);

/// <summary>受注残一覧の1行分（明細の行、または小計の行）。</summary>
/// <param name="Line">明細。小計の行は null。</param>
/// <param name="Label">小計の見出し（「C0001 名称　小計」）。明細の行は空。</param>
/// <param name="Level">小計の段（1は内側、2は得意先別・商品別の外側の得意先の小計）。明細の行は0。</param>
/// <param name="Totals">小計。明細の行は null。</param>
public sealed record OrderBacklogEntry(OrderBacklogLine? Line, string Label, int Level, OrderBacklogTotals? Totals)
{
    /// <summary>小計の行か。</summary>
    public bool IsSubtotal => Line is null;
}

/// <summary>受注残一覧。</summary>
/// <param name="AsOf">基準日（今日。納期超過の判定に使う）。</param>
/// <param name="Conditions">指定した条件（帳票の見出しに出す）。指定がなければ空。</param>
/// <param name="Sort">並び。</param>
/// <param name="Entries">明細の行と小計の行（並べた順）。</param>
/// <param name="Total">合計。</param>
public sealed record OrderBacklogModel(
    DateOnly AsOf, string Conditions, OrderBacklogSort Sort, IReadOnlyList<OrderBacklogEntry> Entries, OrderBacklogTotals Total)
{
    /// <summary>並びの名前（見出し）。</summary>
    /// <param name="sort">並び。</param>
    /// <returns>表示名。</returns>
    public static string SortName(OrderBacklogSort sort) => sort switch
    {
        OrderBacklogSort.Date => "受注日順",
        OrderBacklogSort.Delivery => "納期順",
        OrderBacklogSort.Customer => "得意先別",
        OrderBacklogSort.Product => "商品別",
        OrderBacklogSort.CustomerProduct => "得意先別・商品別",
        _ => sort.ToString(),
    };

    /// <summary>行がないか。</summary>
    public bool IsEmpty => Entries.Count == 0;

    /// <summary>単価が税込（内税）の行があるか。あれば、画面と帳票は、残金額を税抜と税込の列に分けて出す。</summary>
    public bool HasInclusive => Entries.Any(e => e.Line is { IsTaxInclusive: true });
}

/// <summary>受注残一覧の PDF を作る。</summary>
public interface IOrderBacklogRenderer
{
    /// <summary>受注残一覧を PDF にする。</summary>
    /// <param name="model">一覧の内容。</param>
    /// <returns>PDF のバイト列。</returns>
    byte[] Render(OrderBacklogModel model);
}
