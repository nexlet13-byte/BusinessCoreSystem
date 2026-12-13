using BusinessCore.Application.Common;
using BusinessCore.Infrastructure.Identity;
using BusinessCore.Infrastructure.Persistence.Seed;
using BusinessCore.Web.Infrastructure;
using BusinessCore.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace BusinessCore.Web.Controllers;

/// <summary>ログインの画面。</summary>
public sealed class AccountController(
    SignInManager<AppUser> signInManager,
    UserManager<AppUser> userManager,
    IOptions<DemoOptions> demoOptions) : Controller
{
    /// <summary>ログイン画面を表示する。</summary>
    /// <param name="returnUrl">ログイン後に戻る URL。</param>
    /// <returns>画面。</returns>
    [AllowAnonymous]
    [HttpGet]
    public IActionResult Login(string? returnUrl = null) => View(BuildLoginModel(new LoginViewModel { ReturnUrl = returnUrl }));

    /// <summary>ログインする。</summary>
    /// <param name="model">入力内容。</param>
    /// <returns>処理の結果の画面。</returns>
    [AllowAnonymous]
    [HttpPost]
    public async Task<IActionResult> Login(LoginViewModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (!ModelState.IsValid)
        {
            return View(BuildLoginModel(model));
        }

        var result = await signInManager.PasswordSignInAsync(model.Email, model.Password, isPersistent: false, lockoutOnFailure: true);
        if (result.Succeeded)
        {
            return RedirectToLocal(model.ReturnUrl);
        }

        ModelState.AddModelError(string.Empty, result.IsLockedOut
            ? "ログインに続けて失敗したため、しばらくロックされています。"
            : "メールアドレスまたはパスワードが違います。");
        return View(BuildLoginModel(model));
    }

    /// <summary>デモユーザーとしてパスワードなしでログインする（デモ環境のみ）。</summary>
    /// <param name="userName">ログインするデモユーザー名。</param>
    /// <param name="returnUrl">ログイン後に戻る URL。</param>
    /// <returns>成功したら移動先への転送。失敗したらログイン画面。</returns>
    [AllowAnonymous]
    [HttpPost]
    public async Task<IActionResult> DemoLogin(string userName, string? returnUrl = null)
    {
        if (!demoOptions.Value.Enabled || DataSeeder.DemoUsers.All(u => u.UserName != userName))
        {
            return NotFound();
        }

        var user = await userManager.FindByNameAsync(userName);
        if (user is null)
        {
            return NotFound();
        }

        await signInManager.SignInAsync(user, isPersistent: false);
        return RedirectToLocal(returnUrl);
    }

    /// <summary>ログアウトする。</summary>
    /// <returns>処理の結果の画面。</returns>
    [HttpPost]
    public async Task<IActionResult> Logout()
    {
        await signInManager.SignOutAsync();
        return RedirectToAction(nameof(Login));
    }

    /// <summary>権限がない場合の画面を表示する。</summary>
    /// <returns>画面。</returns>
    [AllowAnonymous]
    [HttpGet]
    public IActionResult AccessDenied() => View();

    /// <summary>ログイン画面の表示内容を整える。</summary>
    /// <param name="model">入力内容。</param>
    /// <returns>ログイン画面の表示内容。</returns>
    private LoginViewModel BuildLoginModel(LoginViewModel model)
    {
        model.DemoEnabled = demoOptions.Value.Enabled;
        model.DemoUsers = DataSeeder.DemoUsers
            .Select(u => new DemoUserViewModel(u.UserName, u.DisplayName, u.Label, u.Description))
            .ToList();
        return model;
    }

    /// <summary>アプリ内の URL に移動する（外部の URL はホームにする）。</summary>
    /// <param name="returnUrl">ログイン後に戻る URL。</param>
    /// <returns>画面。</returns>
    private IActionResult RedirectToLocal(string? returnUrl)
        => Url.IsLocalUrl(returnUrl) ? Redirect(returnUrl) : RedirectToAction("Index", "Home");
}
