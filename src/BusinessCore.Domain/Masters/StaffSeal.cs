using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Masters;

/// <summary>担当者印（任意）。ログインユーザーごとに1つ。</summary>
public class StaffSeal : AuditableEntity
{
    public string UserName { get; set; } = string.Empty;

    public int SealImageId { get; set; }
}
