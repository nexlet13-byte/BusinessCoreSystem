using System.Globalization;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Billing;
using BusinessCore.Application.Lookup;
using BusinessCore.Application.Reports;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Permissions;
using BusinessCore.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>売掛金残高一覧表（画面・CSV・PDF）。</summary>
[RequirePermission(PermissionFeature.Invoices, PermissionLevel.View)]
public sealed class ReceivableBalancesController(
    ReceivableBalanceService service, MasterLookupService lookup, TimeProvider timeProvider) : AppController
{
    /// <summary>一覧表の画面を表示する。</summary>
    /// <param name="month">対象の年月（yyyy-MM）。指定がなければ当月。</param>
    /// <param name="staffCode">営業担当者の社員コード。</param>
    /// <param name="customerCodeFrom">請求先コードの開始。</param>
    /// <param name="customerCodeTo">請求先コードの終了。</param>
    /// <param name="subtotals">担当者ごとに小計を出すか。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Index(
        string? month, string? staffCode, string? customerCodeFrom, string? customerCodeTo, bool subtotals, CancellationToken ct)
    {
        ViewBag.Month = month ?? timeProvider.Today().ToString("yyyy-MM", CultureInfo.InvariantCulture);
        ViewBag.StaffCode = staffCode;
        ViewBag.CustomerCodeFrom = customerCodeFrom;
        ViewBag.CustomerCodeTo = customerCodeTo;
        ViewBag.Subtotals = subtotals;
        ViewBag.Staff = await FindAsync(LookupType.Employee, staffCode, ct);
        ViewBag.CustomerFrom = await FindAsync(LookupType.Customer, customerCodeFrom, ct);
        ViewBag.CustomerTo = await FindAsync(LookupType.Customer, customerCodeTo, ct);

        ReceivableBalanceModel? model = null;
        await TryExecuteAsync(async () =>
            model = await service.BuildAsync(Query((string)ViewBag.Month, staffCode, customerCodeFrom, customerCodeTo, subtotals), ct));
        return View(model);
    }

    /// <summary>一覧表の CSV を返す。</summary>
    /// <param name="month">対象の年月（yyyy-MM）。</param>
    /// <param name="staffCode">営業担当者の社員コード。</param>
    /// <param name="customerCodeFrom">請求先コードの開始。</param>
    /// <param name="customerCodeTo">請求先コードの終了。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>CSV のファイル。</returns>
    [HttpGet]
    public async Task<IActionResult> Csv(
        string? month, string? staffCode, string? customerCodeFrom, string? customerCodeTo, CancellationToken ct)
    {
        byte[] file = [];
        ReceivableBalanceQuery? query = null;
        if (!await TryExecuteAsync(async () =>
        {
            query = Query(month, staffCode, customerCodeFrom, customerCodeTo, subtotals: false);
            file = await service.CreateCsvAsync(query, ct);
        }))
        {
            return NotFound();
        }

        return File(file, "text/csv", $"receivable-balance-{query!.Month:yyyyMM}.csv");
    }

    /// <summary>一覧表の PDF を返す。</summary>
    /// <param name="month">対象の年月（yyyy-MM）。</param>
    /// <param name="staffCode">営業担当者の社員コード。</param>
    /// <param name="customerCodeFrom">請求先コードの開始。</param>
    /// <param name="customerCodeTo">請求先コードの終了。</param>
    /// <param name="subtotals">担当者ごとに小計を出すか。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>PDF のファイル。</returns>
    [HttpGet]
    public async Task<IActionResult> Pdf(
        string? month, string? staffCode, string? customerCodeFrom, string? customerCodeTo, bool subtotals, CancellationToken ct)
    {
        byte[] file = [];
        if (!await TryExecuteAsync(async () => file = await service.CreatePdfAsync(
            Query(month, staffCode, customerCodeFrom, customerCodeTo, subtotals), ct)))
        {
            return NotFound();
        }

        return File(file, "application/pdf");
    }

    /// <summary>画面の入力を集計の条件にする。</summary>
    /// <param name="month">対象の年月（yyyy-MM）。</param>
    /// <param name="staffCode">営業担当者の社員コード。</param>
    /// <param name="customerCodeFrom">請求先コードの開始。</param>
    /// <param name="customerCodeTo">請求先コードの終了。</param>
    /// <param name="subtotals">担当者ごとに小計を出すか。</param>
    /// <returns>条件。</returns>
    private static ReceivableBalanceQuery Query(
        string? month, string? staffCode, string? customerCodeFrom, string? customerCodeTo, bool subtotals)
    {
        if (!DateOnly.TryParseExact(month, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            throw new DomainException("対象の年月を指定してください。");
        }

        return new ReceivableBalanceQuery(date, staffCode, customerCodeFrom, customerCodeTo, subtotals);
    }

    /// <summary>コードに一致するマスタを探す（名称の表示用。無効なものも対象）。</summary>
    /// <param name="type">マスタの種類。</param>
    /// <param name="code">コード。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>マスタ。なければ null。</returns>
    private async Task<LookupItem?> FindAsync(LookupType type, string? code, CancellationToken ct)
        => string.IsNullOrWhiteSpace(code) ? null : await lookup.FindByCodeAsync(type, code, includeInactive: true, ct: ct);
}
