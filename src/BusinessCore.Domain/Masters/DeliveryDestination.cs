using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Masters;

/// <summary>納入先マスタ。得意先ごとに複数登録する。</summary>
public class DeliveryDestination : AuditableEntity, IActivatable
{
    /// <summary>得意先の Id。</summary>
    public int CustomerId { get; set; }

    /// <summary>納入先コード（得意先の中で一意）。</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>納入先の名称。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>郵便番号。</summary>
    public string? PostalCode { get; set; }

    /// <summary>住所。</summary>
    public string? Address { get; set; }

    /// <summary>電話番号。</summary>
    public string? Phone { get; set; }

    /// <summary>有効かどうか。無効にした納入先は、新しい伝票では選べない。</summary>
    public bool IsActive { get; set; } = true;
}
