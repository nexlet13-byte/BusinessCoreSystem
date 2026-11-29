using BusinessCore.Application.Lookup;
using BusinessCore.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>マスタ検索（Ajax）。</summary>
public sealed class LookupController(MasterLookupService service) : AppController
{
    [HttpGet]
    public async Task<IActionResult> Search(LookupType type, string? keyword, int page = 1, CancellationToken ct = default)
        => Json(await service.SearchAsync(type, keyword, page, ct));

    [HttpGet]
    public async Task<IActionResult> ByCode(LookupType type, string? code, CancellationToken ct)
    {
        var item = await service.FindByCodeAsync(type, code, ct);
        return item is null ? NotFound() : Json(item);
    }
}
