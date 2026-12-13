using BusinessCore.Domain.Permissions;
using BusinessCore.Application.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>合計残高試算表。照会だけ。</summary>
[RequirePermission(PermissionFeature.Ledgers, PermissionLevel.View)]
public sealed class TrialBalanceController(LedgerService service) : AppController
{
    /// <summary>試算表の画面を表示する。</summary>
    /// <param name="from">期間の開始日。</param>
    /// <param name="to">期間の終了日。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Index(DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        ViewBag.From = from;
        ViewBag.To = to;
        TrialBalanceView? result = null;
        try
        {
            var period = await service.ResolvePeriodAsync(from, to, ct);
            ViewBag.From = period.From;
            ViewBag.To = period.To;
            result = await service.GetTrialBalanceAsync(period, ct);
        }
        catch (DomainException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
        }

        return View(result);
    }
}
