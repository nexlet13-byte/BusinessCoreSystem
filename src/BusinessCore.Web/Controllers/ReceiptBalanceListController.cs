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

/// <summary>入金残一覧（画面・CSV・PDF）。請求先ごとの、いちばん新しい請求書の入金残を並べる。請求書を見る権限と同じ。</summary>
[RequirePermission(PermissionFeature.Invoices, PermissionLevel.View)]
public sealed class ReceiptBalanceListController(
    ReceiptBalanceListService service, MasterLookupService lookup, TimeProvider timeProvider) : AppController
{
    /// <summary>一覧の画面を表示する。</summary>
    /// <param name="input">条件。最初に開いたときは、基準日は今日、入金残があるものだけ。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Index(ReceiptBalanceListInput input, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!input.Searched)
        {
            input.OutstandingOnly = true;
        }

        input.AsOf ??= timeProvider.Today().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        input.Sort ??= ReceiptBalanceSort.Customer;
        ViewBag.Input = input;
        ViewBag.Targets = await lookup.TargetFieldsAsync(input.StaffCode, input.CustomerCodeFrom, input.CustomerCodeTo, ct);

        ReceiptBalanceListModel? model = null;
        await TryExecuteAsync(async () => model = await service.BuildAsync(Query(input), ct));
        return View(model);
    }

    /// <summary>一覧の CSV を返す。</summary>
    /// <param name="input">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>CSV のファイル。</returns>
    [HttpGet]
    public async Task<IActionResult> Csv(ReceiptBalanceListInput input, CancellationToken ct)
    {
        byte[] file = [];
        ReceiptBalanceQuery? query = null;
        if (!await TryExecuteAsync(async () =>
        {
            query = Query(input);
            file = await service.CreateCsvAsync(query, ct);
        }))
        {
            return NotFound();
        }

        return File(file, "text/csv", $"receipt-balance-{query!.AsOf:yyyyMMdd}.csv");
    }

    /// <summary>一覧の PDF を返す。</summary>
    /// <param name="input">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>PDF のファイル。</returns>
    [HttpGet]
    public async Task<IActionResult> Pdf(ReceiptBalanceListInput input, CancellationToken ct)
    {
        byte[] file = [];
        if (!await TryExecuteAsync(async () => file = await service.CreatePdfAsync(Query(input), ct)))
        {
            return NotFound();
        }

        return File(file, "application/pdf");
    }

    /// <summary>画面の入力を条件にする。</summary>
    /// <param name="input">入力内容。</param>
    /// <returns>条件。</returns>
    private ReceiptBalanceQuery Query(ReceiptBalanceListInput input)
    {
        var asOf = string.IsNullOrWhiteSpace(input.AsOf)
            ? timeProvider.Today()
            : DateOnly.TryParseExact(input.AsOf, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                ? date
                : throw new DomainException("基準日を指定してください。");
        return new ReceiptBalanceQuery(
            asOf, input.StaffCode, input.CustomerCodeFrom, input.CustomerCodeTo, input.Sort ?? ReceiptBalanceSort.Customer,
            // 条件を指定せずに開いた（searched がない）ときは、画面と同じく、入金残があるものだけにする。
            input.Searched ? input.OutstandingOnly : true, input.OverdueOnly, input.Subtotals);
    }
}
