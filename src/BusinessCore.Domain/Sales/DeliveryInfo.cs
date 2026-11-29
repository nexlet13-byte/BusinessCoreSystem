namespace BusinessCore.Domain.Sales;

/// <summary>
/// 伝票の納入先。マスタを後で変えても伝票の内容が変わらないように、名称や住所をそのまま保存する。
/// <see cref="DestinationId"/> が null の場合は、マスタにない直送先。
/// </summary>
public sealed record DeliveryInfo(int? DestinationId, string Name, string? PostalCode, string? Address, string? Phone);
