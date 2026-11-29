using System.ComponentModel.DataAnnotations;

namespace BusinessCore.Web.Models;

public sealed class LoginViewModel
{
    [Display(Name = "メールアドレス")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [EmailAddress(ErrorMessage = "{0}の形式が正しくありません。")]
    public string Email { get; set; } = string.Empty;

    [Display(Name = "パスワード")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [DataType(DataType.Password)]
    public string Password { get; set; } = string.Empty;

    public string? ReturnUrl { get; set; }

    public bool DemoEnabled { get; set; }

    public IReadOnlyList<DemoUserViewModel> DemoUsers { get; set; } = [];
}

public sealed record DemoUserViewModel(string UserName, string DisplayName, string RoleName, string Description);
