using BusinessCore.Application.Masters;
using BusinessCore.Application.Masters.CodeMasters;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Permissions;
using BusinessCore.Web.Infrastructure;
using BusinessCore.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>コードと名称のマスタの画面。権限は <see cref="Feature"/> で判定する。</summary>
public abstract class CodeMasterController<T>(CodeMasterService<T> service, ActivationService activation) : AppController
    where T : CodeMaster, new()
{
    /// <summary>画面に出すマスタの名前。</summary>
    protected abstract string Label { get; }

    protected abstract int NameMaxLength { get; }

    /// <summary>虫眼鏡の検索の種類。</summary>
    protected abstract string LookupName { get; }

    /// <summary>権限を判定する機能。</summary>
    protected abstract PermissionFeature Feature { get; }

    private bool CanEdit => HttpContext.Can(Feature, PermissionLevel.Edit);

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

    [HttpGet]
    public IActionResult Create() => CanEdit ? Form(new CodeMasterInput(), id: null) : Forbid();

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

    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
        => CanEdit ? Form(await service.GetForEditAsync(id, ct), id) : Forbid();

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

    private ViewResult Form(CodeMasterInput input, int? id)
    {
        SetCommonViewData();
        ViewBag.Id = id;
        ViewBag.NameMaxLength = NameMaxLength;
        return View("CodeMaster/Edit", input);
    }

    private void SetCommonViewData()
    {
        ViewBag.Label = Label;
        ViewBag.LookupName = LookupName;
        ViewBag.CanEdit = CanEdit;
        ViewBag.Feature = Feature;
    }

    [HttpPost]
    public Task<IActionResult> SetActive(int id, bool active, CancellationToken ct)
        => HttpContext.Can(Feature, PermissionLevel.Cancel)
            ? SetActiveAsync<T>(activation, id, active, Label, ct)
            : Task.FromResult<IActionResult>(Forbid());
}
