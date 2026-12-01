using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Masters;

/// <summary>休日マスタ（祝日と会社の休日）。土日は登録しなくても休日。</summary>
public class Holiday : AuditableEntity
{
    public const int NameMaxLength = 50;

    public DateOnly Date { get; set; }

    public string Name { get; set; } = string.Empty;
}
