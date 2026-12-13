namespace BusinessCore.Domain.Sales;

/// <summary>
/// 受注と違う単位で出荷する場合の、その行の単位。
/// 換算数量は、この単位1つが基準単位いくつか。単価はこの単位の単価（税抜）。
/// </summary>
/// <param name="Unit">単位名。</param>
/// <param name="ConversionQuantity">換算数量（この単位1つが基準単位いくつか）。</param>
/// <param name="UnitPrice">この単位の単価（税抜）。</param>
public sealed record ShipmentUnit(string Unit, decimal ConversionQuantity, decimal UnitPrice);
