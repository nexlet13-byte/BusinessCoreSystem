using BusinessCore.Domain.Masters;
using BusinessCore.Application.Masters;
using BusinessCore.Domain.Permissions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Lookup;
using BusinessCore.Application.Masters.Products;
using BusinessCore.Web.Infrastructure;
using BusinessCore.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>商品マスタ。照会は全員、登録・変更は営業と管理者。</summary>
[RequirePermission(PermissionFeature.Products, PermissionLevel.View)]
public sealed class ProductsController(ProductService service, MasterLookupService lookup, ActivationService activation) : AppController
{
    /// <summary>商品の一覧画面を表示する。</summary>
    /// <param name="keyword">検索の文字列。</param>
    /// <param name="includeInactive">無効なものも表示するか。</param>
    /// <param name="page">ページ番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Index(string? keyword, bool includeInactive = false, int page = 1, CancellationToken ct = default)
    {
        var result = await service.SearchAsync(new ProductSearch(keyword, includeInactive, page), ct);
        ViewBag.Keyword = keyword;
        ViewBag.IncludeInactive = includeInactive;
        ViewBag.Pager = PagerViewModel.From(result, new Dictionary<string, string?>
        {
            ["keyword"] = keyword,
            ["includeInactive"] = includeInactive.ToString(),
        });
        return View(result);
    }

    /// <summary>商品の登録画面を表示する。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    [RequirePermission(PermissionFeature.Products, PermissionLevel.Edit)]
    [HttpGet]
    public async Task<IActionResult> Create(CancellationToken ct) => await FormViewAsync("Create", new ProductInput(), ct);

    /// <summary>商品を登録する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.Products, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Create(ProductInput input, CancellationToken ct)
    {
        input.IncludeCost = CostFieldsSubmitted();
        if (!await TryExecuteAsync(() => service.CreateAsync(input, ct)))
        {
            return await FormViewAsync("Create", input, ct);
        }

        SetSuccessMessage($"商品「{input.Name}」を登録しました。");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>商品の編集画面を表示する。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    [RequirePermission(PermissionFeature.Products, PermissionLevel.Edit)]
    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        ViewBag.Id = id;
        return await FormViewAsync("Edit", await service.GetForEditAsync(id, ct), ct);
    }

    /// <summary>商品を変更する。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.Products, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Edit(int id, ProductInput input, CancellationToken ct)
    {
        input.IncludeCost = CostFieldsSubmitted();
        if (!await TryExecuteAsync(() => service.UpdateAsync(id, input, ct)))
        {
            ViewBag.Id = id;
            return await FormViewAsync("Edit", input, ct);
        }

        SetSuccessMessage($"商品「{input.Name}」を更新しました。");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// 原価の項目を保存してよいか。「原価」の照会権限があり、かつ画面が原価の項目を送ってきたときだけ true。
    /// 画面を開いたあとに権限が付いた場合（欄がなかった画面からの保存）に、原価を空で上書きしないため。
    /// </summary>
    /// <returns>原価の項目を保存してよいなら true。</returns>
    private bool CostFieldsSubmitted()
        => HttpContext.Can(PermissionFeature.Costs, PermissionLevel.View)
           && Request.HasFormContentType && Request.Form.ContainsKey(nameof(ProductInput.CostPrice));

    /// <summary>選択肢を用意して商品の入力画面を表示する。</summary>
    /// <param name="viewName">表示するビュー名。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    private async Task<IActionResult> FormViewAsync(string viewName, ProductInput input, CancellationToken ct)
    {
        var unitIds = input.Units.Select(u => u.UnitId).Append(input.UnitId).OfType<int>().Distinct().ToList();
        var units = await lookup.GetByIdsAsync(LookupType.Unit, unitIds, ct);
        ViewBag.UnitItem = input.UnitId is { } unitId ? units.GetValueOrDefault(unitId) : null;
        ViewBag.UnitItems = units;
        // 編集のときは、変えられない設定とその理由（登録のときは、変えられない設定はない）。
        ViewBag.Locks = ViewBag.Id is int productId ? await service.GetChangeLocksAsync(productId, ct) : null;
        // 原価の項目は、専用機能「原価」の照会権限がある利用者にだけ出す。
        input.IncludeCost = HttpContext.Can(PermissionFeature.Costs, PermissionLevel.View);
        return View(viewName, input);
    }

    /// <summary>商品を無効にする、または有効に戻す。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="active">有効にするなら true。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.Products, PermissionLevel.Cancel)]
    [HttpPost]
    public Task<IActionResult> SetActive(int id, bool active, CancellationToken ct)
        => SetActiveAsync<Product>(activation, id, active, "商品", ct);
}
