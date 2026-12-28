using System.Globalization;

namespace BusinessCore.Application.Sales;

/// <summary>
/// 数量の表示。基準単位の数量を、伝票の単位（端数は基準単位）か基準単位で表す（丸めない）。
/// 在庫単位の小数での表示（<see cref="InStockUnit"/>）だけは、小数第3位に丸める（表示用）。
/// </summary>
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

    /// <summary>在庫単位の小数の桁数（表示用。4桁目を四捨五入する）。</summary>
    public const int StockUnitDecimalPlaces = 3;

    /// <summary>
    /// 在庫単位での表示（小数）。在庫単位がない（換算数量が1で単位名が空）ならそのままの数値。
    /// それ以外は、在庫単位の数量を小数第3位に四捨五入して「1.583箱」のように表す。表示用で、在庫の数量は丸めない。
    /// </summary>
    /// <param name="baseQuantity">基準単位の数量。</param>
    /// <param name="conversionQuantity">換算数量。</param>
    /// <param name="unit">在庫単位。</param>
    /// <returns>表示する文字列。</returns>
    public static string InStockUnit(decimal baseQuantity, decimal conversionQuantity, string unit)
        => conversionQuantity == 1 && unit.Length == 0
            ? Number(baseQuantity)
            : Math.Round(baseQuantity / conversionQuantity, StockUnitDecimalPlaces, MidpointRounding.AwayFromZero)
                .ToString("#,##0.###", CultureInfo.InvariantCulture) + unit;

    /// <summary>数値を表示形式の文字列にする。</summary>
    /// <param name="value">数値。</param>
    /// <returns>表示する文字列。</returns>
    private static string Number(decimal value) => value.ToString(Format, CultureInfo.InvariantCulture);
}
