using Microsoft.AspNetCore.Identity;

namespace BusinessCore.Infrastructure.Identity;

/// <summary>ログインユーザー。</summary>
public class AppUser : IdentityUser
{
    /// <summary>画面に表示する氏名。</summary>
    public string DisplayName { get; set; } = string.Empty;
}
