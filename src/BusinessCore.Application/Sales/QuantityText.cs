using System.Globalization;

namespace BusinessCore.Application.Sales;

/// <summary>数量の表示。基準単位の数量を、伝票の単位（端数は基準単位）か基準単位で表す。丸めない。</summary>
public static class QuantityText
{
    /// <summary>数量の表示形式。</summary>
    private const string Format = "#,##0.#####";

    /// <summary>
    /// 伝票の単位での表示。換算数量が1ならそのままの数値。
    /// それ以外は「1ケース14本」のように、整数の単位と端数の基準単位で表す（端数を丸めない）。
    /// </summary>
    /// <param name="baseQuantity">基準単位の数量。</param>
    /// <param name="conversionQuantity">換算数量。</param>
    /// <param name="unit">伝票の単位。</param>
    /// <param name="baseUnit">基準単位。</param>
    /// <returns>表示する文字列。</returns>
    public static string InUnits(decimal baseQuantity, decimal conversionQuantity, string unit, string baseUnit)
    {
        if (conversionQuantity == 1)
        {
            return Number(baseQuantity);
        }

        var sign = baseQuantity < 0 ? "-" : string.Empty;
        var (units, remainder) = Domain.Masters.ProductUnit.Split(Math.Abs(baseQuantity), conversionQuantity);
        return (units, remainder) switch
        {
            (0, 0) => $"0{unit}",
            (0, _) => $"{sign}{Number(remainder)}{baseUnit}",
            (_, 0) => $"{sign}{Number(units)}{unit}",
            _ => $"{sign}{Number(units)}{unit}{Number(remainder)}{baseUnit}",
        };
    }

    /// <summary>基準単位での表示。換算数量が1ならそのままの数値。</summary>
    /// <param name="baseQuantity">基準単位の数量。</param>
    /// <param name="conversionQuantity">換算数量。</param>
    /// <param name="baseUnit">基準単位。</param>
    /// <returns>表示する文字列。</returns>
    public static string InBase(decimal baseQuantity, decimal conversionQuantity, string baseUnit)
        => conversionQuantity == 1 ? Number(baseQuantity) : $"{Number(baseQuantity)}{baseUnit}";

    /// <summary>
    /// 在庫単位の数量の、整数の単位の部分（「2ケース」）。端数は <see cref="StockRest"/>。
    /// 在庫単位がない（換算数量が1で単位名が空）ならそのままの数値。負の数量は「-2ケース」。
    /// </summary>
    /// <param name="baseQuantity">基準単位の数量。</param>
    /// <param name="conversionQuantity">換算数量。</param>
    /// <param name="unit">在庫単位。</param>
    /// <returns>表示する文字列。</returns>
    public static string StockWhole(decimal baseQuantity, decimal conversionQuantity, string unit)
    {
        if (conversionQuantity == 1 && unit.Length == 0)
        {
            return Number(baseQuantity);
        }

        var (units, _) = Domain.Masters.ProductUnit.Split(Math.Abs(baseQuantity), conversionQuantity);
        return $"{(baseQuantity < 0 && units != 0 ? "-" : string.Empty)}{Number(units)}{unit}";
    }

    /// <summary>
    /// 在庫単位の数量の、端数の基準単位の部分（「4本」）。端数がなければ（在庫単位がないときも）空。負の数量は「-4本」。
    /// </summary>
    /// <param name="baseQuantity">基準単位の数量。</param>
    /// <param name="conversionQuantity">換算数量。</param>
    /// <param name="unit">在庫単位。</param>
    /// <param name="baseUnit">基準単位。</param>
    /// <returns>表示する文字列。</returns>
    public static string StockRest(decimal baseQuantity, decimal conversionQuantity, string unit, string baseUnit)
    {
        if (conversionQuantity == 1 && unit.Length == 0)
        {
            return string.Empty;
        }

        var (_, remainder) = Domain.Masters.ProductUnit.Split(Math.Abs(baseQuantity), conversionQuantity);
        return remainder == 0 ? string.Empty : $"{(baseQuantity < 0 ? "-" : string.Empty)}{Number(remainder)}{baseUnit}";
    }

    /// <summary>
    /// 在庫単位の数量を、整数の単位と端数をつなげた1つの文字列にする（「2ケース4本」。整数の単位が0なら「4本」）。丸めない。
    /// </summary>
    /// <param name="baseQuantity">基準単位の数量。</param>
    /// <param name="conversionQuantity">換算数量。</param>
    /// <param name="unit">在庫単位。</param>
    /// <param name="baseUnit">基準単位。</param>
    /// <returns>表示する文字列。</returns>
    public static string InStockUnitSplit(decimal baseQuantity, decimal conversionQuantity, string unit, string baseUnit)
    {
        var rest = StockRest(baseQuantity, conversionQuantity, unit, baseUnit);
        var (units, _) = Domain.Masters.ProductUnit.Split(Math.Abs(baseQuantity), conversionQuantity);
        return rest.Length > 0 && units == 0 ? rest : StockWhole(baseQuantity, conversionQuantity, unit) + rest;
    }

    /// <summary>数値を表示形式の文字列にする。</summary>
    /// <param name="value">数値。</param>
    /// <returns>表示する文字列。</returns>
    private static string Number(decimal value) => value.ToString(Format, CultureInfo.InvariantCulture);
}
