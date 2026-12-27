using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Inventory;
using BusinessCore.Application.Lookup;
using BusinessCore.Domain.Permissions;
using BusinessCore.Web.Infrastructure;
using BusinessCore.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>開始在庫（前のシステムから引き継ぐ在庫の登録）。</summary>
[RequirePermission(PermissionFeature.Inventory, PermissionLevel.View)]
public sealed class InventoryOpeningsController(
    InventoryOpeningService service, InventoryService inventory, MasterLookupService lookup, TimeProvider timeProvider) : AppController
{
    /// <summary>開始在庫の一覧を表示する。</summary>
    /// <param name="page">ページ番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Index(int page = 1, CancellationToken ct = default)
    {
        var result = await service.SearchAsync(page, ct);
        ViewBag.Pager = PagerViewModel.From(result, new Dictionary<string, string?>());
        return View(result);
    }

    /// <summary>開始在庫の詳細を表示する。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Details(int id, CancellationToken ct) => View(await service.GetAsync(id, ct));

    /// <summary>開始在庫の登録画面を表示する。倉庫は会社マスタの既定の倉庫、基準日は今日が初期値。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    [RequirePermission(PermissionFeature.Inventory, PermissionLevel.Edit)]
    [HttpGet]
    public async Task<IActionResult> Create(CancellationToken ct)
        => await FormViewAsync(
            new InventoryOpeningInput
            {
                WarehouseId = await inventory.DefaultWarehouseIdAsync(ct), OpeningDate = timeProvider.Today(), Lines = [new InventoryOpeningLineInput()],
            },
            ct);

    /// <summary>開始在庫を登録する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>登録したら詳細、入力に誤りがあれば登録画面。</returns>
    [RequirePermission(PermissionFeature.Inventory, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Create(InventoryOpeningInput input, CancellationToken ct)
    {
        // 商品も数量も評価額も入力していない行は取り除く。
        RemoveBlankLines(input.Lines, l => l.IsBlank, input);
        var id = 0;
        if (!ModelState.IsValid || !await TryExecuteAsync(async () => id = await service.CreateAsync(input, ct)))
        {
            return await FormViewAsync(input, ct);
        }

        SetSuccessMessage("開始在庫を登録しました。");
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>開始在庫を取り消す。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>詳細画面。</returns>
    [RequirePermission(PermissionFeature.Inventory, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Cancel(int id, string rowVersion, CancellationToken ct)
    {
        if (await TryExecuteAsync(() => service.CancelAsync(id, rowVersion, ct)))
        {
            SetSuccessMessage("開始在庫を取り消しました。");
        }
        else
        {
            TempData["Error"] = string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>選択肢を用意して登録画面を表示する。選んだ商品は、画面に出す名称を引いておく。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    private async Task<IActionResult> FormViewAsync(InventoryOpeningInput input, CancellationToken ct)
    {
        if (input.Lines.Count == 0)
        {
            input.Lines.Add(new InventoryOpeningLineInput());
        }

        var ids = input.Lines.Select(l => l.ProductId).OfType<int>().Distinct().ToList();
        ViewBag.ProductItems = ids.Count == 0
            ? new Dictionary<int, LookupItem>()
            : await lookup.GetByIdsAsync(LookupType.Product, ids, ct);
        ViewBag.Warehouses = await inventory.WarehouseOptionsAsync(activeOnly: true, ct);
        return View("Create", input);
    }
}
