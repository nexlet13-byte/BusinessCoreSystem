using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Masters;

/// <summary>納入先マスタ。得意先ごとに複数登録する。</summary>
public class DeliveryDestination : AuditableEntity, IActivatable
{
    public int CustomerId { get; set; }

    /// <summary>納入先コード（得意先の中で一意）。</summary>
    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? PostalCode { get; set; }

    public string? Address { get; set; }

    public string? Phone { get; set; }

    public bool IsActive { get; set; } = true;
}
