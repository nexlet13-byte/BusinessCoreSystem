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
    private const int ImportRequestLimit = 2 * 1024 * 1024;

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

    /// <summary>CSV の取り込み画面を表示する。倉庫は会社マスタの既定の倉庫、基準日は今日が初期値。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    [RequirePermission(PermissionFeature.Inventory, PermissionLevel.Edit)]
    [HttpGet]
    public async Task<IActionResult> Import(CancellationToken ct)
        => await ImportViewAsync(
            new InventoryOpeningInput { WarehouseId = await inventory.DefaultWarehouseIdAsync(ct), OpeningDate = timeProvider.Today() }, null, ct);

    /// <summary>取り込み用の雛形の CSV を返す。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>CSV ファイル。</returns>
    [RequirePermission(PermissionFeature.Inventory, PermissionLevel.Edit)]
    [HttpGet]
    public async Task<IActionResult> Template(CancellationToken ct)
        => File(await service.TemplateAsync(ct), "text/csv", "inventory-opening.csv");

    /// <summary>CSV の開始在庫を、1伝票で取り込む。</summary>
    /// <param name="input">倉庫・基準日・備考・送信番号。</param>
    /// <param name="file">CSV ファイル。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>成功したら詳細、誤りがあれば取り込み画面。</returns>
    [RequirePermission(PermissionFeature.Inventory, PermissionLevel.Edit)]
    [HttpPost]
    [RequestSizeLimit(ImportRequestLimit)]
    public async Task<IActionResult> Import(InventoryOpeningInput input, IFormFile? file, CancellationToken ct)
    {
        byte[] content = [];
        if (file is not null)
        {
            using var stream = new MemoryStream();
            await file.CopyToAsync(stream, ct);
            content = stream.ToArray();
        }

        InventoryOpeningImportResult? result = null;
        if (!ModelState.IsValid || !await TryExecuteAsync(async () => result = await service.ImportAsync(input, content, ct)) || result!.Errors.Count > 0)
        {
            return await ImportViewAsync(input, result?.Errors, ct);
        }

        if (result.AlreadyRegistered)
        {
            TempData["Error"] = "この画面からの取り込みは、登録済みです（今回の CSV は登録していません）。続けて取り込むときは、取り込み画面を開き直してください。";
        }
        else
        {
            SetSuccessMessage($"{result.Lines} 行を取り込みました（数量も評価額も空の行 {result.Skipped} 件は飛ばしました）。");
        }

        return RedirectToAction(nameof(Details), new { id = result.OpeningId });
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

    /// <summary>選択肢を用意して取り込み画面を表示する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="errors">取り込めなかった行。なければ null。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    private async Task<IActionResult> ImportViewAsync(InventoryOpeningInput input, IReadOnlyList<InventoryOpeningImportError>? errors, CancellationToken ct)
    {
        ViewBag.Warehouses = await inventory.WarehouseOptionsAsync(activeOnly: true, ct);
        ViewBag.Errors = errors;
        return View("Import", input);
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
