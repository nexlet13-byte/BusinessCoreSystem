using System.Globalization;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Reports;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Billing;

/// <summary>売掛金年齢表の条件。</summary>
/// <param name="Month">対象の月の初日（その月末の残高を分ける）。</param>
/// <param name="StaffCode">営業担当者の社員コード（指定なしは全員）。</param>
/// <param name="CustomerCodeFrom">請求先コードの開始。</param>
/// <param name="CustomerCodeTo">請求先コードの終了。</param>
/// <param name="Subtotals">担当者ごとに小計を出すか。</param>
public sealed record ReceivableAgingQuery(
    DateOnly Month, string? StaffCode = null, string? CustomerCodeFrom = null, string? CustomerCodeTo = null, bool Subtotals = false);

/// <summary>
/// 月末の売掛金を、発生した月ごとに分ける（年齢表）。残高は仕訳の売掛金から求めるので、
/// 合計は売掛金残高一覧表の月末残高や試算表の売掛金と一致する。入金は古い分から充当する（先入先出）。
/// </summary>
/// <param name="db">データベース。</param>
/// <param name="renderer">PDF を作る処理。</param>
public sealed class ReceivableAgingService(IAppDbContext db, IReceivableAgingRenderer renderer)
{
    /// <summary>年齢表の内容を作る。</summary>
    /// <param name="query">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>年齢表。</returns>
    public async Task<ReceivableAgingModel> BuildAsync(ReceivableAgingQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var month = new DateOnly(query.Month.Year, query.Month.Month, 1);
        var end = new DateOnly(month.Year, month.Month, DateTime.DaysInMonth(month.Year, month.Month));
        var targets = await ReportTargets.LoadAsync(db, query.StaffCode, query.CustomerCodeFrom, query.CustomerCodeTo, ct);

        var amounts = await AgeAsync(month, end, ct);
        var ids = amounts.Where(a => !a.Value.IsEmpty).Select(a => a.Key).ToList();
        var customers = await db.Customers.AsNoTracking().Where(c => ids.Contains(c.Id)).ToListAsync(ct);
        var rows = customers
            .Where(targets.Matches)
            .OrderBy(c => c.Code, StringComparer.Ordinal)
            .Select(c =>
            {
                var staff = targets.StaffOf(c);
                return new ReceivableAgingRow(c.Code, c.Name, staff?.Code, staff?.Name, amounts[c.Id]);
            })
            .ToList();
        var groups = ReportTargets.Group(rows, r => (r.StaffCode, r.StaffName), query.Subtotals)
            .Select(g => new ReceivableAgingGroup(g.Label, g.Rows))
            .ToList();
        return new ReceivableAgingModel(month, targets.Description, groups);
    }

    /// <summary>年齢表を CSV にする。表計算ソフトで加工できるように、小計と合計の行は入れない。</summary>
    /// <param name="query">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>CSV の中身。</returns>
    public async Task<byte[]> CreateCsvAsync(ReceivableAgingQuery query, CancellationToken ct = default)
    {
        var model = await BuildAsync(query, ct);
        var month = model.Month.ToString("yyyy/MM", CultureInfo.InvariantCulture);
        string[] header =
        [
            "年月", "担当者コード", "担当者名", "請求先コード", "請求先名", "当月", "1か月前", "2か月前", "3か月以上前", "合計",
        ];
        var lines = model.Groups.SelectMany(g => g.Rows).Select(r =>
        {
            var a = r.Amounts;
            decimal[] values = [a.Current, a.OneMonth, a.TwoMonths, a.ThreeMonthsOrMore, a.Total];
            return new[] { month, Csv.Text(r.StaffCode ?? ""), Csv.Text(r.StaffName ?? ""), Csv.Text(r.CustomerCode), Csv.Text(r.CustomerName) }
                .Concat(values.Select(v => v.ToString("0", CultureInfo.InvariantCulture)));
        });
        return Csv.Write(new[] { header.AsEnumerable() }.Concat(lines));
    }

    /// <summary>年齢表を PDF にする。</summary>
    /// <param name="query">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>PDF の中身。</returns>
    public async Task<byte[]> CreatePdfAsync(ReceivableAgingQuery query, CancellationToken ct = default)
        => renderer.Render(await BuildAsync(query, ct));

    /// <summary>
    /// 請求先ごとに、月末までの仕訳の売掛金から残高と月ごとの借方を求め、発生月で分ける。
    /// 開始残高の仕訳は切替日の月に発生したものとして扱う（本当の発生月は分からないため）。
    /// </summary>
    /// <param name="month">対象の月の初日。</param>
    /// <param name="end">月末。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>請求先の Id と、発生月で分けた金額。</returns>
    private async Task<Dictionary<int, AgingBuckets>> AgeAsync(DateOnly month, DateOnly end, CancellationToken ct)
    {
        var receivableId = await db.Accounts
            .Where(a => a.Code == SystemAccountCodes.AccountsReceivable).Select(a => a.Id).SingleAsync(ct);
        var totals = await (
            from entry in db.JournalEntries
            where entry.EntryDate <= end
            from line in entry.Lines
            where line.AccountId == receivableId && line.CustomerId != null
            group line by new { line.CustomerId, entry.EntryDate.Year, entry.EntryDate.Month } into g
            select new
            {
                CustomerId = g.Key.CustomerId!.Value, g.Key.Year, g.Key.Month,
                Debit = g.Sum(l => l.Debit), Credit = g.Sum(l => l.Credit),
            }).ToListAsync(ct);

        return totals.GroupBy(t => t.CustomerId).ToDictionary(
            g => g.Key,
            g => ReceivableAging.Allocate(
                g.Sum(t => t.Debit - t.Credit),
                g.GroupBy(t => ReceivableAging.MonthsBefore(month, t.Year, t.Month)).ToDictionary(d => d.Key, d => d.Sum(t => t.Debit))));
    }
}
