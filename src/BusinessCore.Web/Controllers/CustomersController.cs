using BusinessCore.Application.Common;
using BusinessCore.Application.Masters.Customers;
using BusinessCore.Web.Infrastructure;
using BusinessCore.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>得意先マスタ。照会は全員、登録・変更は営業と管理者。</summary>
public sealed class CustomersController(CustomerService service) : AppController
{
    public async Task<IActionResult> Index(string? keyword, bool includeInactive = false, int page = 1, CancellationToken ct = default)
    {
        var result = await service.SearchAsync(new CustomerSearch(keyword, includeInactive, page), ct);
        ViewBag.Keyword = keyword;
        ViewBag.IncludeInactive = includeInactive;
        ViewBag.Pager = PagerViewModel.From(result, new Dictionary<string, string?>
        {
            ["keyword"] = keyword,
            ["includeInactive"] = includeInactive.ToString(),
        });
        return View(result);
    }

    [Authorize(Roles = Roles.SalesOrAdmin)]
    [HttpGet]
    public IActionResult Create() => View(new CustomerInput());

    [Authorize(Roles = Roles.SalesOrAdmin)]
    [HttpPost]
    public async Task<IActionResult> Create(CustomerInput input, CancellationToken ct)
    {
        if (!await TryExecuteAsync(() => service.CreateAsync(input, ct)))
        {
            return View(input);
        }

        SetSuccessMessage($"得意先「{input.Name}」を登録しました。");
        return RedirectToAction(nameof(Index));
    }

    [Authorize(Roles = Roles.SalesOrAdmin)]
    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        ViewBag.Id = id;
        return View(await service.GetForEditAsync(id, ct));
    }

    [Authorize(Roles = Roles.SalesOrAdmin)]
    [HttpPost]
    public async Task<IActionResult> Edit(int id, CustomerInput input, CancellationToken ct)
    {
        if (!await TryExecuteAsync(() => service.UpdateAsync(id, input, ct)))
        {
            ViewBag.Id = id;
            return View(input);
        }

        SetSuccessMessage($"得意先「{input.Name}」を更新しました。");
        return RedirectToAction(nameof(Index));
    }
}
