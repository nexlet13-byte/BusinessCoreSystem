using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Permissions;
using BusinessCore.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>
/// 売上ダッシュボードの JSON API（読み取り専用）。ブラウザの TypeScript（tools/sales-dashboard）が読む。
/// 認証は画面と同じ Cookie、または Bearer（API トークン。権限はトークンの権限で判定する）。認証できなければ 401、権限がなければ 403 を返す（ログイン画面へはリダイレクトしない）。
/// </summary>
/// <param name="service">ダッシュボードの内容を作る処理。</param>
/// <param name="timeProvider">今日の日付を決める時計。</param>
[ApiController]
[Route("api/sales-dashboard")]
[RequirePermission(PermissionFeature.SalesSlips, PermissionLevel.View)]
public sealed class SalesDashboardApiController(SalesDashboardService service, TimeProvider timeProvider) : ControllerBase
{
    /// <summary>ダッシュボードの内容を返す。</summary>
    /// <param name="from">売上日の開始（省略時は、11か月前の月初）。</param>
    /// <param name="to">売上日の終了（省略時は、今日）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>ダッシュボード。期間が正しくなければ 400。</returns>
    [HttpGet]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<SalesDashboardModel>> Get(DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var today = timeProvider.Today();
        var end = to ?? today;
        var start = from ?? SalesDashboardService.DefaultFrom(end);
        try
        {
            return await service.BuildAsync(start, end, ct);
        }
        catch (DomainException ex)
        {
            return Problem(title: "条件が正しくありません。", detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }
}
