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
/// 月末の売掛金を、発生した月ごとに分ける（年齢表）。残高は月次残高と仕訳の売掛金から求めるので、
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
        // 条件に合う請求先を読み、金額のあるものだけを残す（Id の一覧を IN 句で渡さない）。
        var customers = await ReportTargets.Slim(targets.Filter(db.Customers)).ToListAsync(ct);
        var rows = customers
            .Where(c => amounts.TryGetValue(c.Id, out var a) && !a.IsEmpty)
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
                .Concat(values.Select(v => Csv.Amount(v)));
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
    /// 請求先ごとに、月末までの売掛金（月次残高と、月の途中で終わる分の仕訳）から月ごとの借方と、貸方の合計を求め、発生月で分ける。
    /// 売上の取消・訂正の赤伝は、元の伝票の月の借方から引く（取り消した売上が、取消した月の売上と混ざらないように）。
    /// 返品などで月の借方がマイナスになる分は、古い売掛金から充当する。
    /// 開始残高は切替日の月に発生したものとして扱う（本当の発生月は分からないため）。
    /// </summary>
    /// <param name="month">対象の月の初日。</param>
    /// <param name="end">月末。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>請求先の Id と、発生月で分けた金額。</returns>
    internal async Task<Dictionary<int, AgingBuckets>> AgeAsync(DateOnly month, DateOnly end, CancellationToken ct)
    {
        var receivableId = await db.Accounts
            .Where(a => a.Code == SystemAccountCodes.AccountsReceivable).Select(a => a.Id).SingleAsync(ct);

        // まるごとの月は月次残高から、月の途中で終わる分（end が月末でないとき）だけ仕訳から読む。
        var endExclusive = end.AddDays(1);
        var tailStart = new DateOnly(endExclusive.Year, endExclusive.Month, 1);
        var months = await db.MonthlyBalances.AsNoTracking()
            .Where(b => b.AccountId == receivableId && b.CustomerId != MonthlyBalance.NoCustomer && b.MonthStart < tailStart)
            .Select(b => new { b.CustomerId, b.MonthStart.Year, b.MonthStart.Month, b.Debit, b.Credit })
            .ToListAsync(ct);
        var tail = await (
            from entry in db.JournalEntries
            where entry.EntryDate >= tailStart && entry.EntryDate <= end
            from line in entry.Lines
            where line.AccountId == receivableId && line.CustomerId != null
            group line by new { line.CustomerId, entry.EntryDate.Year, entry.EntryDate.Month } into g
            select new
            {
                CustomerId = g.Key.CustomerId!.Value, g.Key.Year, g.Key.Month,
                Debit = g.Sum(l => l.Debit), Credit = g.Sum(l => l.Credit),
            }).ToListAsync(ct);
        var totals = months.Concat(tail).ToList();

        var debits = new Dictionary<(int CustomerId, int Year, int Month), decimal>();
        var credits = new Dictionary<int, decimal>();
        void AddDebit(int customerId, int year, int monthNumber, decimal amount)
            => debits[(customerId, year, monthNumber)] = debits.GetValueOrDefault((customerId, year, monthNumber)) + amount;

        foreach (var t in totals)
        {
            AddDebit(t.CustomerId, t.Year, t.Month, t.Debit);
            credits[t.CustomerId] = credits.GetValueOrDefault(t.CustomerId) + t.Credit;
        }

        // 売上の赤伝の借方（マイナス）を、元の伝票の月へ付け替える。
        foreach (var reversal in await ReversalLinesAsync(receivableId, end, ct))
        {
            AddDebit(reversal.CustomerId, reversal.EntryDate.Year, reversal.EntryDate.Month, -reversal.Debit);
            AddDebit(reversal.CustomerId, reversal.OriginalDate.Year, reversal.OriginalDate.Month, reversal.Debit);
        }

        var byCustomer = debits.ToLookup(d => d.Key.CustomerId);
        return byCustomer.Select(g => g.Key).Concat(credits.Keys).Distinct().ToDictionary(
            id => id,
            id => ReceivableAging.Allocate(
                credits.GetValueOrDefault(id),
                byCustomer[id].GroupBy(d => ReceivableAging.MonthsBefore(month, d.Key.Year, d.Key.Month))
                    .ToDictionary(m => m.Key, m => m.Sum(d => d.Value))));
    }

    /// <summary>月末までの売上の赤伝の、売掛金の行を、元の伝票の日付と合わせて返す。</summary>
    /// <param name="receivableId">売掛金の勘定科目の Id。</param>
    /// <param name="end">月末。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>赤伝の行。</returns>
    private async Task<List<ReversalLine>> ReversalLinesAsync(int receivableId, DateOnly end, CancellationToken ct)
    {
        // 赤伝・元の伝票・仕訳を1つの問い合わせで結合する（赤伝の仕訳 Id の一覧を作って IN 句で渡さない）。
        var lines = await (
            from red in db.SalesSlips
            where red.ReversalOfId != null && red.JournalEntryId != null
            join original in db.SalesSlips on red.ReversalOfId equals original.Id
            where original.SalesDate != null
            join entry in db.JournalEntries on red.JournalEntryId equals entry.Id
            where entry.EntryDate <= end
            from line in entry.Lines
            where line.AccountId == receivableId && line.CustomerId != null
            select new { entry.EntryDate, CustomerId = line.CustomerId!.Value, OriginalDate = original.SalesDate!.Value, line.Debit }).ToListAsync(ct);
        return lines.Select(l => new ReversalLine(l.CustomerId, l.EntryDate, l.OriginalDate, l.Debit)).ToList();
    }

    /// <summary>売上の赤伝の、売掛金の行。</summary>
    /// <param name="CustomerId">請求先の Id。</param>
    /// <param name="EntryDate">赤伝の仕訳の日付。</param>
    /// <param name="OriginalDate">元の伝票の売上日。</param>
    /// <param name="Debit">借方（赤伝なのでマイナス）。</param>
    private sealed record ReversalLine(int CustomerId, DateOnly EntryDate, DateOnly OriginalDate, decimal Debit);
}
