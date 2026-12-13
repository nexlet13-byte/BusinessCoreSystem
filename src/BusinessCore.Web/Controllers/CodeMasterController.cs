using BusinessCore.Application.Masters;
using BusinessCore.Application.Masters.CodeMasters;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Permissions;
using BusinessCore.Web.Infrastructure;
using BusinessCore.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>コードと名称のマスタの画面。権限は <see cref="Feature"/> で判定する。</summary>
/// <typeparam name="T">マスタの型。</typeparam>
public abstract class CodeMasterController<T>(CodeMasterService<T> service, ActivationService activation) : AppController
    where T : CodeMaster, new()
{
    /// <summary>画面に出すマスタの名前。</summary>
    protected abstract string Label { get; }

    /// <summary>名称の最大文字数。</summary>
    protected abstract int NameMaxLength { get; }

    /// <summary>虫眼鏡の検索の種類。</summary>
    protected abstract string LookupName { get; }

    /// <summary>権限を判定する機能。</summary>
    protected abstract PermissionFeature Feature { get; }

    /// <summary>ログインユーザーが登録・変更できるか。</summary>
    private bool CanEdit => HttpContext.Can(Feature, PermissionLevel.Edit);

    /// <summary>コードマスタの一覧画面を表示する。</summary>
    /// <param name="keyword">検索の文字列。</param>
    /// <param name="includeInactive">無効なものも表示するか。</param>
    /// <param name="page">ページ番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Index(string? keyword, bool includeInactive = false, int page = 1, CancellationToken ct = default)
    {
        var result = await service.SearchAsync(keyword, includeInactive, page, ct);
        SetCommonViewData();
        ViewBag.Keyword = keyword;
        ViewBag.IncludeInactive = includeInactive;
        ViewBag.Pager = PagerViewModel.From(result, new Dictionary<string, string?>
        {
            ["keyword"] = keyword,
            ["includeInactive"] = includeInactive.ToString(),
        });
        return View("CodeMaster/Index", result);
    }

    /// <summary>コードマスタの登録画面を表示する。</summary>
    /// <returns>画面。</returns>
    [HttpGet]
    public IActionResult Create() => CanEdit ? Form(new CodeMasterInput(), id: null) : Forbid();

    /// <summary>コードマスタを登録する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [HttpPost]
    public async Task<IActionResult> Create(CodeMasterInput input, CancellationToken ct)
    {
        if (!CanEdit)
        {
            return Forbid();
        }

        if (!await TryExecuteAsync(() => service.CreateAsync(input, NameMaxLength, ct)))
        {
            return Form(input, id: null);
        }

        SetSuccessMessage($"{Label}「{input.Name}」を登録しました。");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>コードマスタの編集画面を表示する。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
        => CanEdit ? Form(await service.GetForEditAsync(id, ct), id) : Forbid();

    /// <summary>コードマスタを変更する。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [HttpPost]
    public async Task<IActionResult> Edit(int id, CodeMasterInput input, CancellationToken ct)
    {
        if (!CanEdit)
        {
            return Forbid();
        }

        if (!await TryExecuteAsync(() => service.UpdateAsync(id, input, NameMaxLength, ct)))
        {
            return Form(input, id);
        }

        SetSuccessMessage($"{Label}「{input.Name}」を更新しました。");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>編集画面を表示する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="id">対象の Id。</param>
    /// <returns>編集画面。</returns>
    private ViewResult Form(CodeMasterInput input, int? id)
    {
        SetCommonViewData();
        ViewBag.Id = id;
        ViewBag.NameMaxLength = NameMaxLength;
        return View("CodeMaster/Edit", input);
    }

    /// <summary>共通の表示項目を用意する。</summary>
    private void SetCommonViewData()
    {
        ViewBag.Label = Label;
        ViewBag.LookupName = LookupName;
        ViewBag.CanEdit = CanEdit;
        ViewBag.Feature = Feature;
    }

    /// <summary>コードマスタを無効にする、または有効に戻す。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="active">有効にするなら true。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [HttpPost]
    public Task<IActionResult> SetActive(int id, bool active, CancellationToken ct)
        => HttpContext.Can(Feature, PermissionLevel.Cancel)
            ? SetActiveAsync<T>(activation, id, active, Label, ct)
            : Task.FromResult<IActionResult>(Forbid());
}
