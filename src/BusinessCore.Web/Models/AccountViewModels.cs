using System.ComponentModel.DataAnnotations;

namespace BusinessCore.Web.Models;

/// <summary>ログイン画面の入力と表示内容。</summary>
public sealed class LoginViewModel
{
    /// <summary>メールアドレス。</summary>
    [Display(Name = "メールアドレス")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [EmailAddress(ErrorMessage = "{0}の形式が正しくありません。")]
    public string Email { get; set; } = string.Empty;

    /// <summary>パスワード。</summary>
    [Display(Name = "パスワード")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [DataType(DataType.Password)]
    public string Password { get; set; } = string.Empty;

    /// <summary>ログイン後に戻る URL。</summary>
    public string? ReturnUrl { get; set; }

    /// <summary>デモユーザーのボタンを表示するか。</summary>
    public bool DemoEnabled { get; set; }

    /// <summary>デモユーザーの一覧。</summary>
    public IReadOnlyList<DemoUserViewModel> DemoUsers { get; set; } = [];
}

/// <summary>ログイン画面に表示するデモユーザー。</summary>
/// <param name="UserName">ログインに使うユーザー名。</param>
/// <param name="DisplayName">表示名。</param>
/// <param name="RoleName">役割の名称。</param>
/// <param name="Description">説明。</param>
public sealed record DemoUserViewModel(string UserName, string DisplayName, string RoleName, string Description);
