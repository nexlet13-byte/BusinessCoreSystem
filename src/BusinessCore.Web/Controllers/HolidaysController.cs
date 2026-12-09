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
    public async Task<IActionResult> Index(int? year, CancellationToken ct)
    {
        var today = timeProvider.Today();
        var selected = year is >= 1 and <= 9999 ? year.Value : today.Year;
        ViewBag.Year = selected;
        ViewBag.Years = (await service.YearsAsync(ct)).Append(today.Year).Append(selected).Distinct().Order().ToList();
        return View(await service.ListAsync(selected, ct));
    }

    [RequirePermission(PermissionFeature.Holidays, PermissionLevel.Edit)]
    [HttpGet]
    public IActionResult Create() => View("Edit", new HolidayInput());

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

    [RequirePermission(PermissionFeature.Holidays, PermissionLevel.Edit)]
    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        ViewBag.Id = id;
        return View(await service.GetForEditAsync(id, ct));
    }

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

    [RequirePermission(PermissionFeature.Holidays, PermissionLevel.Cancel)]
    [HttpPost]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var deleted = await service.DeleteAsync(id, ct);
        SetSuccessMessage($"休日「{deleted.Name}」（{deleted.Date:yyyy/MM/dd}）を削除しました。");
        return RedirectToAction(nameof(Index), new { year = deleted.Date.Year });
    }
}
