using System.Globalization;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Lookup;
using BusinessCore.Application.Reports;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Permissions;
using BusinessCore.Web.Infrastructure;
using BusinessCore.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>売上明細一覧（画面・CSV・PDF）。売上日の期間の明細を、1明細1行で並べる。</summary>
[RequirePermission(PermissionFeature.SalesSlips, PermissionLevel.View)]
public sealed class SalesDetailsController(
    SalesDetailListService service, MasterLookupService lookup, TimeProvider timeProvider) : AppController
{
    /// <summary>画面の1ページに出す行数（明細の行と小計の行）。</summary>
    private const int PageSize = 100;

    /// <summary>一覧の画面を表示する。</summary>
    /// <param name="input">条件。売上日の指定がなければ当月、並びの指定がなければ売上日順。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    public async Task<IActionResult> Index(SalesDetailListInput input, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.From is null && input.To is null)
        {
            var today = timeProvider.Today();
            input.From = Format(new DateOnly(today.Year, today.Month, 1));
            input.To = Format(new DateOnly(today.Year, today.Month, DateTime.DaysInMonth(today.Year, today.Month)));
        }

        input.Sort ??= SalesDetailSort.Date;
        ViewBag.Input = input;
        ViewBag.Targets = await lookup.TargetFieldsAsync(input.StaffCode, input.CustomerCodeFrom, input.CustomerCodeTo, ct, "得意先");
        ViewBag.Product = string.IsNullOrWhiteSpace(input.ProductCode)
            ? null
            : await lookup.FindByCodeAsync(LookupType.Product, input.ProductCode, includeInactive: true, ct: ct);

        SalesDetailListModel? model = null;
        await TryExecuteAsync(async () => model = await service.BuildAsync(Query(input), ct));
        if (model is not null)
        {
            var paged = Paginate(model.Entries, input.Page);
            ViewBag.Entries = paged;
            // 件数は、小計の行を除いた明細の数（合計の行と同じ数）にする。
            ViewBag.Pager = new PagerViewModel(paged.Page, paged.TotalPages, model.Total.Count, new Dictionary<string, string?>
            {
                ["from"] = input.From,
                ["to"] = input.To,
                ["sort"] = input.Sort.ToString(),
                ["staffCode"] = input.StaffCode,
                ["customerCodeFrom"] = input.CustomerCodeFrom,
                ["customerCodeTo"] = input.CustomerCodeTo,
                ["productCode"] = input.ProductCode,
            });
        }

        return View(model);
    }

    /// <summary>一覧の CSV を返す。</summary>
    /// <param name="input">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>CSV のファイル。</returns>
    [HttpGet]
    public async Task<IActionResult> Csv(SalesDetailListInput input, CancellationToken ct)
    {
        byte[] file = [];
        SalesDetailListQuery? query = null;
        if (!await TryExecuteAsync(async () =>
        {
            query = Query(input);
            file = await service.CreateCsvAsync(query, ct);
        }))
        {
            return NotFound();
        }

        return File(file, "text/csv", $"sales-detail-list-{query!.From:yyyyMMdd}-{query.To:yyyyMMdd}.csv");
    }

    /// <summary>一覧の PDF を返す。</summary>
    /// <param name="input">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>PDF のファイル。</returns>
    [HttpGet]
    public async Task<IActionResult> Pdf(SalesDetailListInput input, CancellationToken ct)
    {
        byte[] file = [];
        if (!await TryExecuteAsync(async () => file = await service.CreatePdfAsync(Query(input), ct)))
        {
            return NotFound();
        }

        return File(file, "application/pdf");
    }

    /// <summary>行をページに分ける。範囲外のページ番号は、先頭か最後のページにする。</summary>
    /// <param name="entries">明細の行と小計の行。</param>
    /// <param name="page">ページ番号。</param>
    /// <returns>そのページの行。</returns>
    private static PagedResult<SalesDetailEntry> Paginate(IReadOnlyList<SalesDetailEntry> entries, int page)
    {
        var totalPages = Math.Max(1, (int)Math.Ceiling(entries.Count / (double)PageSize));
        var current = Math.Clamp(page, 1, totalPages);
        return new PagedResult<SalesDetailEntry>([.. entries.Skip((current - 1) * PageSize).Take(PageSize)], current, PageSize, entries.Count);
    }

    /// <summary>日付を入力欄の形にする。</summary>
    /// <param name="date">日付。</param>
    /// <returns>yyyy-MM-dd の文字列。</returns>
    private static string Format(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>画面の入力を一覧の条件にする。</summary>
    /// <param name="input">入力内容。</param>
    /// <returns>条件。</returns>
    private static SalesDetailListQuery Query(SalesDetailListInput input)
    {
        static DateOnly Date(string? value)
            => DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                ? date
                : throw new DomainException("売上日の範囲を指定してください。");

        return new SalesDetailListQuery(
            Date(input.From), Date(input.To), input.Sort ?? SalesDetailSort.Date,
            input.StaffCode, input.CustomerCodeFrom, input.CustomerCodeTo, input.ProductCode);
    }
}
