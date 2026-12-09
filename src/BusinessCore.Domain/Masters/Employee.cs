using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Masters;

/// <summary>社員マスタ。伝票の担当者になる。ログインユーザーと紐づけると、担当者の初期値と担当者印に使う。</summary>
public class Employee : AuditableEntity, IActivatable
{
    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? NameKana { get; set; }

    public int? DepartmentId { get; set; }

    /// <summary>ログインユーザー名。1ユーザーは1社員まで。</summary>
    public string? UserName { get; set; }

    /// <summary>担当者印（任意）。</summary>
    public int? SealImageId { get; set; }

    public bool IsActive { get; set; } = true;
}
