using System.Globalization;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Lookup;
using BusinessCore.Application.Reports;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Permissions;
using BusinessCore.Web.Infrastructure;
using BusinessCore.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>売上集計（画面・CSV・PDF）。日報・月報・得意先別・担当者別・商品別などを、軸の選び方で出す。</summary>
[RequirePermission(PermissionFeature.SalesSlips, PermissionLevel.View)]
public sealed class SalesSummaryController(
    SalesSummaryService service, MasterLookupService lookup, TimeProvider timeProvider) : AppController
{
    /// <summary>集計の画面を表示する。</summary>
    /// <param name="input">条件。売上日の指定がなければ当月、軸の指定がなければ売上日。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Index(SalesSummaryInput input, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.From is null && input.To is null)
        {
            var today = timeProvider.Today();
            input.From = Format(new DateOnly(today.Year, today.Month, 1));
            input.To = Format(new DateOnly(today.Year, today.Month, DateTime.DaysInMonth(today.Year, today.Month)));
        }

        input.First ??= SalesSummaryAxis.Day;
        ViewBag.Input = input;
        ViewBag.Targets = await lookup.TargetFieldsAsync(input.StaffCode, input.CustomerCodeFrom, input.CustomerCodeTo, ct, "得意先");

        SalesSummaryModel? model = null;
        await TryExecuteAsync(async () => model = await service.BuildAsync(Query(input), ct));
        return View(model);
    }

    /// <summary>集計の CSV を返す。</summary>
    /// <param name="input">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>CSV のファイル。</returns>
    [HttpGet]
    public async Task<IActionResult> Csv(SalesSummaryInput input, CancellationToken ct)
    {
        byte[] file = [];
        SalesSummaryQuery? query = null;
        if (!await TryExecuteAsync(async () =>
        {
            query = Query(input);
            file = await service.CreateCsvAsync(query, ct);
        }))
        {
            return NotFound();
        }

        return File(file, "text/csv", $"sales-summary-{query!.From:yyyyMMdd}-{query.To:yyyyMMdd}.csv");
    }

    /// <summary>集計の PDF を返す。</summary>
    /// <param name="input">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>PDF のファイル。</returns>
    [HttpGet]
    public async Task<IActionResult> Pdf(SalesSummaryInput input, CancellationToken ct)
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
    private static SalesSummaryQuery Query(SalesSummaryInput input)
    {
        static DateOnly Date(string? value)
            => DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                ? date
                : throw new DomainException("売上日の範囲を指定してください。");

        return new SalesSummaryQuery(
            Date(input.From), Date(input.To), input.First ?? SalesSummaryAxis.Day, input.Second,
            input.StaffCode, input.CustomerCodeFrom, input.CustomerCodeTo, input.Compare);
    }
}
