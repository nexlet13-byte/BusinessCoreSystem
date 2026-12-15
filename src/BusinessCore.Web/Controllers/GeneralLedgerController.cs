using BusinessCore.Domain.Permissions;
using BusinessCore.Application.Accounting;
using BusinessCore.Application.Lookup;
using BusinessCore.Domain.Common;
using BusinessCore.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>総勘定元帳（得意先を指定すると、その得意先の分だけになる）。照会だけ。</summary>
[RequirePermission(PermissionFeature.Ledgers, PermissionLevel.View)]
public sealed class GeneralLedgerController(LedgerService service, MasterLookupService lookup) : AppController
{
    /// <summary>総勘定元帳の画面を表示する。</summary>
    /// <param name="accountCode">勘定科目コード。</param>
    /// <param name="customerCode">得意先コード。</param>
    /// <param name="from">期間の開始日。</param>
    /// <param name="to">期間の終了日。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Index(
        string? accountCode, string? customerCode, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        ViewBag.Accounts = await service.GetAccountsAsync(ct);
        ViewBag.AccountCode = accountCode;
        ViewBag.From = from;
        ViewBag.To = to;
        ViewBag.CustomerCode = customerCode;
        var customer = string.IsNullOrWhiteSpace(customerCode)
            ? null
            : await lookup.FindByCodeAsync(LookupType.Customer, customerCode, includeInactive: true, ct: ct);
        ViewBag.Customer = customer;

        LedgerView? result = null;
        try
        {
            var period = await service.ResolvePeriodAsync(from, to, ct);
            ViewBag.From = period.From;
            ViewBag.To = period.To;
            if (!string.IsNullOrWhiteSpace(customerCode) && customer is null)
            {
                // 見つからない得意先のまま、全件の元帳を見せない。
                ModelState.AddModelError(string.Empty, $"得意先コード「{customerCode}」は見つかりません。");
            }
            else if (!string.IsNullOrEmpty(accountCode))
            {
                result = await service.GetLedgerAsync(accountCode, period, customer?.Id, ct);
            }
        }
        catch (DomainException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
        }

        return View(result);
    }
}
