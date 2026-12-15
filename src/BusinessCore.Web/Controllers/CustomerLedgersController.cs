using System.Globalization;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Billing;
using BusinessCore.Application.Lookup;
using BusinessCore.Application.Reports;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Permissions;
using BusinessCore.Web.Infrastructure;
using BusinessCore.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>得意先元帳（画面・CSV・PDF）。</summary>
[RequirePermission(PermissionFeature.Invoices, PermissionLevel.View)]
public sealed class CustomerLedgersController(
    CustomerLedgerService service, MasterLookupService lookup, TimeProvider timeProvider) : AppController
{
    /// <summary>元帳の画面を表示する。</summary>
    /// <param name="input">条件。期間の指定がなければ当月。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Index(CustomerLedgerInput input, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.From is null && input.To is null)
        {
            var today = timeProvider.Today();
            input.From = Format(new DateOnly(today.Year, today.Month, 1));
            input.To = Format(new DateOnly(today.Year, today.Month, DateTime.DaysInMonth(today.Year, today.Month)));
        }

        ViewBag.Input = input;
        ViewBag.Targets = await lookup.TargetFieldsAsync(input.StaffCode, input.CustomerCodeFrom, input.CustomerCodeTo, ct, "得意先");

        CustomerLedgerScreen? model = null;
        await TryExecuteAsync(async () => model = await service.BuildScreenAsync(Query(input), input.Show, ct));
        return View(model);
    }

    /// <summary>元帳の CSV を返す。</summary>
    /// <param name="input">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>CSV のファイル。</returns>
    [HttpGet]
    public async Task<IActionResult> Csv(CustomerLedgerInput input, CancellationToken ct)
    {
        byte[] file = [];
        CustomerLedgerQuery? query = null;
        if (!await TryExecuteAsync(async () =>
        {
            query = Query(input);
            file = await service.CreateCsvAsync(query, ct);
        }))
        {
            return NotFound();
        }

        return File(file, "text/csv", $"customer-ledger-{query!.From:yyyyMMdd}-{query.To:yyyyMMdd}.csv");
    }

    /// <summary>元帳の PDF を返す。</summary>
    /// <param name="input">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>PDF のファイル。</returns>
    [HttpGet]
    public async Task<IActionResult> Pdf(CustomerLedgerInput input, CancellationToken ct)
    {
        byte[] file = [];
        if (!await TryExecuteAsync(async () => file = await service.CreatePdfAsync(Query(input), ct)))
        {
            return NotFound();
        }

        return File(file, "application/pdf");
    }

    /// <summary>日付を入力欄の形にする。</summary>
    /// <param name="date">日付。</param>
    /// <returns>yyyy-MM-dd の文字列。</returns>
    private static string Format(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>画面の入力を集計の条件にする。</summary>
    /// <param name="input">入力内容。</param>
    /// <returns>条件。</returns>
    private static CustomerLedgerQuery Query(CustomerLedgerInput input)
    {
        static DateOnly Date(string? value)
            => DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                ? date
                : throw new DomainException("期間を指定してください。");

        return new CustomerLedgerQuery(
            Date(input.From), Date(input.To), input.Unit != CustomerLedgerInput.ByCustomer,
            input.StaffCode, input.CustomerCodeFrom, input.CustomerCodeTo);
    }
}
