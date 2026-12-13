using BusinessCore.Domain.Permissions;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Masters.Holidays;
using BusinessCore.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>休日マスタ。照会は全員、登録・変更・削除は経理と管理者。</summary>
[RequirePermission(PermissionFeature.Holidays, PermissionLevel.View)]
public sealed class HolidaysController(HolidayService service, TimeProvider timeProvider) : AppController
{
    /// <summary>休日の一覧画面を表示する。</summary>
    /// <param name="year">表示する年。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Index(int? year, CancellationToken ct)
    {
        var today = timeProvider.Today();
        var selected = year is >= 1 and <= 9999 ? year.Value : today.Year;
        ViewBag.Year = selected;
        ViewBag.Years = (await service.YearsAsync(ct)).Append(today.Year).Append(selected).Distinct().Order().ToList();
        return View(await service.ListAsync(selected, ct));
    }

    /// <summary>休日の登録画面を表示する。</summary>
    /// <returns>画面。</returns>
    [RequirePermission(PermissionFeature.Holidays, PermissionLevel.Edit)]
    [HttpGet]
    public IActionResult Create() => View("Edit", new HolidayInput());

    /// <summary>休日を登録する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.Holidays, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Create(HolidayInput input, CancellationToken ct)
    {
        if (!await TryExecuteAsync(() => service.CreateAsync(input, ct)))
        {
            return View("Edit", input);
        }

        SetSuccessMessage($"休日「{input.Name}」を登録しました。");
        return RedirectToAction(nameof(Index), new { year = input.Date!.Value.Year });
    }

    /// <summary>休日の編集画面を表示する。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    [RequirePermission(PermissionFeature.Holidays, PermissionLevel.Edit)]
    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        ViewBag.Id = id;
        return View(await service.GetForEditAsync(id, ct));
    }

    /// <summary>休日を変更する。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.Holidays, PermissionLevel.Edit)]
    [HttpPost]
    public async Task<IActionResult> Edit(int id, HolidayInput input, CancellationToken ct)
    {
        if (!await TryExecuteAsync(() => service.UpdateAsync(id, input, ct)))
        {
            ViewBag.Id = id;
            return View(input);
        }

        SetSuccessMessage($"休日「{input.Name}」を更新しました。");
        return RedirectToAction(nameof(Index), new { year = input.Date!.Value.Year });
    }

    /// <summary>休日を削除する。</summary>
    /// <param name="id">対象の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>処理の結果の画面。</returns>
    [RequirePermission(PermissionFeature.Holidays, PermissionLevel.Cancel)]
    [HttpPost]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var deleted = await service.DeleteAsync(id, ct);
        SetSuccessMessage($"休日「{deleted.Name}」（{deleted.Date:yyyy/MM/dd}）を削除しました。");
        return RedirectToAction(nameof(Index), new { year = deleted.Date.Year });
    }
}
