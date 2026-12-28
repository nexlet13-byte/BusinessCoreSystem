using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Masters;

/// <summary>
/// 商品の販売単位。基準単位（<see cref="Product.UnitId"/>）のほかに、ボールやケースなどを登録する。
/// 換算数量は「この単位1つが、基準単位いくつか」。
/// </summary>
public class ProductUnit : AuditableEntity
{
    /// <summary>1つの商品に登録できる単位の数（基準単位を含む）。</summary>
    public const int MaxCount = 4;

    /// <summary>換算数量の小数の桁数。</summary>
    public const int ConversionDecimalPlaces = 3;

    /// <summary>換算数量の上限。</summary>
    public const decimal MaxConversion = 999_999.999m;

    /// <summary>商品の Id。</summary>
    public int ProductId { get; set; }

    /// <summary>新しい商品と一緒に登録するときの参照（1回の保存で、商品の Id を引き継ぐ）。</summary>
    public Product? Product { get; set; }

    /// <summary>単位マスタの Id。</summary>
    public int UnitId { get; set; }

    /// <summary>換算数量（基準単位の数）。</summary>
    public decimal ConversionQuantity { get; set; }

    /// <summary>この単位の単価（商品の「単価は税込」と同じ基準）。空なら「基準単価 × 換算数量」。</summary>
    public decimal? UnitPrice { get; set; }

    /// <summary>仕入単価の小数の桁数。</summary>
    public const int PurchasePriceDecimalPlaces = 3;

    /// <summary>この単位の仕入単価（税抜）。空なら「原価単価 × 換算数量」。</summary>
    public decimal? PurchasePrice { get; set; }

    /// <summary>表示順。</summary>
    public int DisplayOrder { get; set; }

    /// <summary>この単位の単価。登録がなければ、基準単価に換算数量を掛ける。</summary>
    /// <param name="baseUnitPrice">商品の基準単位の単価。</param>
    /// <returns>この単位の単価。</returns>
    public decimal PriceFor(decimal baseUnitPrice)
        => UnitPrice ?? Math.Round(baseUnitPrice * ConversionQuantity, UnitPriceDecimalPlaces, MidpointRounding.AwayFromZero);

    /// <summary>この単位の仕入単価（税抜）。登録がなければ、基準単位の原価単価に換算数量を掛ける。</summary>
    /// <param name="baseCostPrice">商品の基準単位の原価単価。</param>
    /// <returns>この単位の仕入単価。</returns>
    public decimal PurchasePriceFor(decimal baseCostPrice)
        => PurchasePrice ?? Math.Round(baseCostPrice * ConversionQuantity, PurchasePriceDecimalPlaces, MidpointRounding.AwayFromZero);

    /// <summary>単価の小数の桁数。</summary>
    private const int UnitPriceDecimalPlaces = 3;

    /// <summary>単価の上限（decimal(18,3) に入る最大値）。</summary>
    public const decimal MaxUnitPrice = 999_999_999_999_999.999m;

    /// <summary>
    /// 換算数量を変えたときの単価。いまの単位の単価を基準単位あたりにして、新しい換算数量を掛ける（小数第3位に四捨五入）。
    /// </summary>
    /// <param name="price">いまの単価。</param>
    /// <param name="conversion">いまの換算数量。</param>
    /// <param name="newConversion">新しい換算数量。</param>
    /// <returns>換算し直した単価。</returns>
    public static decimal ConvertPrice(decimal price, decimal conversion, decimal newConversion)
    {
        if (price < 0 || conversion <= 0 || newConversion is <= 0 or > MaxConversion)
        {
            throw new ArgumentOutOfRangeException(nameof(price), "単価と換算数量が範囲外です。");
        }

        try
        {
            var result = Math.Round(price / conversion * newConversion, UnitPriceDecimalPlaces, MidpointRounding.AwayFromZero);
            return result <= MaxUnitPrice ? result : throw new ArgumentOutOfRangeException(nameof(price), "単価が大きすぎます。");
        }
        catch (OverflowException ex)
        {
            throw new ArgumentOutOfRangeException(nameof(price), ex.Message);
        }
    }

    /// <summary>
    /// 基準単位の数量を、換算数量で割った整数の単位と、残りの基準単位に分ける。丸めないので、端数で本当の残りが分からなくならない。
    /// 例：38本を24本入りで分けると、1ケースと14本。
    /// </summary>
    /// <param name="baseQuantity">基準単位の数量。</param>
    /// <param name="conversionQuantity">換算数量。</param>
    /// <returns>整数の単位数と、残りの基準単位の数量。</returns>
    public static (decimal Units, decimal Remainder) Split(decimal baseQuantity, decimal conversionQuantity)
    {
        if (conversionQuantity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(conversionQuantity), conversionQuantity, "換算数量は0より大きい値にしてください。");
        }

        var units = Math.Truncate(baseQuantity / conversionQuantity);
        return (units, baseQuantity - units * conversionQuantity);
    }

    /// <summary>
    /// 追加する単位の組み合わせを確認する。
    /// </summary>
    /// <param name="baseUnitId">基準単位。</param>
    /// <param name="units">基準単位のほかに登録する単位。</param>
    public static void Validate(int baseUnitId, IReadOnlyList<(int UnitId, decimal ConversionQuantity, decimal? UnitPrice)> units)
    {
        ArgumentNullException.ThrowIfNull(units);
        if (units.Count > MaxCount - 1)
        {
            throw new DomainException($"単位は基準単位を含めて{MaxCount}つまで登録できます。");
        }

        if (units.Select(u => u.UnitId).Distinct().Count() != units.Count)
        {
            throw new DomainException("同じ単位を2回登録することはできません。");
        }

        foreach (var (unitId, conversion, price) in units)
        {
            if (unitId == baseUnitId)
            {
                throw new DomainException("基準単位は、追加の単位に登録できません。");
            }

            if (conversion is <= 0 or > MaxConversion || Math.Round(conversion, ConversionDecimalPlaces) != conversion)
            {
                throw new DomainException(
                    $"換算数量は0より大きく、{MaxConversion:#,##0.###}以下の、小数{ConversionDecimalPlaces}桁までで入力してください。");
            }

            if (price is { } p && (p < 0 || Math.Round(p, UnitPriceDecimalPlaces) != p))
            {
                throw new DomainException($"単価は0以上の、小数{UnitPriceDecimalPlaces}桁までで入力してください。");
            }
        }
    }
}
