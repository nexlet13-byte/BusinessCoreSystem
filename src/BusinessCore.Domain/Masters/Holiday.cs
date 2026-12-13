using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Masters;

/// <summary>休日マスタ（祝日と会社の休日）。土日は登録しなくても休日。</summary>
public class Holiday : AuditableEntity
{
    /// <summary>休日名の最大文字数。</summary>
    public const int NameMaxLength = 50;

    /// <summary>休日の日付。</summary>
    public DateOnly Date { get; set; }

    /// <summary>休日の名称。</summary>
    public string Name { get; set; } = string.Empty;
}
