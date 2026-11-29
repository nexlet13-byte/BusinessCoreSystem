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

public sealed class AccountController(
    SignInManager<AppUser> signInManager,
    UserManager<AppUser> userManager,
    IOptions<DemoOptions> demoOptions) : Controller
{
    [AllowAnonymous]
    [HttpGet]
    public IActionResult Login(string? returnUrl = null) => View(BuildLoginModel(new LoginViewModel { ReturnUrl = returnUrl }));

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

    [HttpPost]
    public async Task<IActionResult> Logout()
    {
        await signInManager.SignOutAsync();
        return RedirectToAction(nameof(Login));
    }

    [AllowAnonymous]
    [HttpGet]
    public IActionResult AccessDenied() => View();

    private LoginViewModel BuildLoginModel(LoginViewModel model)
    {
        model.DemoEnabled = demoOptions.Value.Enabled;
        model.DemoUsers = DataSeeder.DemoUsers
            .Select(u => new DemoUserViewModel(u.UserName, u.DisplayName, Roles.DisplayName(u.Role), u.Role switch
            {
                Roles.Admin => "すべての機能を操作できます",
                Roles.Sales => "得意先・商品・受注・出荷を担当します",
                Roles.Accounting => "請求・入金・仕訳・勘定科目を担当します",
                _ => string.Empty,
            }))
            .ToList();
        return model;
    }

    private IActionResult RedirectToLocal(string? returnUrl)
        => Url.IsLocalUrl(returnUrl) ? Redirect(returnUrl) : RedirectToAction("Index", "Home");
}
