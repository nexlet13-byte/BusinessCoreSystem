namespace BusinessCore.Domain.Sales;

/// <summary>
/// 伝票の納入先。マスタを後で変えても伝票の内容が変わらないように、名称や住所をそのまま保存する。
/// <see cref="DestinationId"/> が null の場合は、マスタにない直送先。
/// </summary>
/// <param name="DestinationId">納入先マスタの Id（マスタにない直送先は null）。</param>
/// <param name="Name">納入先の名称。</param>
/// <param name="PostalCode">郵便番号。</param>
/// <param name="Address">住所。</param>
/// <param name="Phone">電話番号。</param>
public sealed record DeliveryInfo(int? DestinationId, string Name, string? PostalCode, string? Address, string? Phone);
