using BusinessCore.Application.Common;
using BusinessCore.Application.Integration;
using BusinessCore.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>
/// 連携用アカウント（API トークン）の管理。夜間バッチなど、外部のプログラムが本体の API を呼ぶための身元を作り、権限・有効期限の変更、トークンの再発行、失効をする。
/// 管理者だけが使える（トークンを発行できる人は、そのトークンの権限を使えることになるため、権限の機能は作らない）。
/// </summary>
/// <param name="service">連携用アカウントの管理の処理。</param>
[Authorize(Roles = Roles.Admin)]
public sealed class ApiClientsController(ApiClientService service) : AppController
{
    /// <summary>連携用アカウントの一覧を表示する。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Index(CancellationToken ct) => View(await service.ListAsync(ct));

    /// <summary>作成の画面を表示する。</summary>
    /// <returns>画面。</returns>
    [HttpGet]
    public IActionResult Create() => View("Edit", ApiClientInput.Blank());

    /// <summary>連携用アカウントを作り、トークンを表示する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>トークンの画面（作れなければ入力画面）。</returns>
    [HttpPost]
    public async Task<IActionResult> Create(ApiClientInput input, CancellationToken ct)
    {
        IssuedApiToken? issued = null;
        if (!await TryExecuteAsync(async () => issued = await service.CreateAsync(input, ct)))
        {
            return View("Edit", input);
        }

        return IssuedView(issued!);
    }

    /// <summary>権限・有効期限の変更の画面を表示する。</summary>
    /// <param name="id">連携用アカウントの Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct) => View(await service.GetAsync(id, ct));

    /// <summary>権限・有効期限を保存する。</summary>
    /// <param name="id">連携用アカウントの Id。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [HttpPost]
    public async Task<IActionResult> Edit(int id, ApiClientInput input, CancellationToken ct)
    {
        if (!await TryExecuteAsync(() => service.UpdateAsync(id, input, ct)))
        {
            input.Id = id;
            input.Name = (await service.GetAsync(id, ct)).Name;
            return View(input);
        }

        SetSuccessMessage("連携用アカウントを保存しました。");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>トークンを再発行する。</summary>
    /// <param name="id">連携用アカウントの Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>トークンの画面（できなければ一覧にエラーを付けて）。</returns>
    [HttpPost]
    public async Task<IActionResult> Reissue(int id, CancellationToken ct)
    {
        IssuedApiToken? issued = null;
        if (!await TryExecuteAsync(async () => issued = await service.ReissueAsync(id, ct)))
        {
            SetErrorMessage(string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage)));
            return RedirectToAction(nameof(Index));
        }

        return IssuedView(issued!);
    }

    /// <summary>連携用アカウントを失効させる。</summary>
    /// <param name="id">連携用アカウントの Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧。</returns>
    [HttpPost]
    public async Task<IActionResult> Revoke(int id, CancellationToken ct)
    {
        await service.RevokeAsync(id, ct);
        SetSuccessMessage("連携用アカウントを失効しました。トークンは使えなくなりました。");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>発行したトークンを見せる画面。トークンはこの1回しか見られないので、保存させない（キャッシュしない）。</summary>
    /// <param name="issued">発行したトークン。</param>
    /// <returns>画面。</returns>
    private ViewResult IssuedView(IssuedApiToken issued)
    {
        Response.Headers.CacheControl = "no-store";
        return View("Issued", issued);
    }
}
