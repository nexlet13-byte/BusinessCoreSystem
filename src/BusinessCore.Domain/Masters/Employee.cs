using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Masters;

/// <summary>社員マスタ。伝票の担当者になる。ログインユーザーと紐づけると、担当者の初期値と担当者印に使う。</summary>
public class Employee : AuditableEntity, IActivatable
{
    /// <summary>社員コード。</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>氏名。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>氏名のカナ。</summary>
    public string? NameKana { get; set; }

    /// <summary>所属する部署の Id（未所属は null）。</summary>
    public int? DepartmentId { get; set; }

    /// <summary>ログインユーザー名。1ユーザーは1社員まで。</summary>
    public string? UserName { get; set; }

    /// <summary>担当者印（任意）。</summary>
    public int? SealImageId { get; set; }

    /// <summary>有効かどうか。無効にした社員は、権限がなくなり、担当者に選べない。</summary>
    public bool IsActive { get; set; } = true;
}
