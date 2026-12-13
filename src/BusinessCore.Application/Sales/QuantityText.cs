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

    /// <summary>数値を表示形式の文字列にする。</summary>
    /// <param name="value">数値。</param>
    /// <returns>表示する文字列。</returns>
    private static string Number(decimal value) => value.ToString(Format, CultureInfo.InvariantCulture);
}
