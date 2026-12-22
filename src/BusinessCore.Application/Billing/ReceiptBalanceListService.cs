using System.Globalization;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Reports;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Billing;

/// <summary>入金残一覧の条件。</summary>
/// <param name="AsOf">基準日（この日までに締めた請求書と、この日までの入金で求める）。</param>
/// <param name="StaffCode">営業担当者の社員コード（指定なしは全員）。</param>
/// <param name="CustomerCodeFrom">請求先コードの開始。</param>
/// <param name="CustomerCodeTo">請求先コードの終了。</param>
/// <param name="Sort">並び。</param>
/// <param name="OutstandingOnly">入金残が0でない請求先だけにするか。</param>
/// <param name="OverdueOnly">入金予定日を過ぎても入金残がある請求先だけにするか。</param>
/// <param name="Subtotals">担当者ごとに小計を出すか。</param>
public sealed record ReceiptBalanceQuery(
    DateOnly AsOf, string? StaffCode = null, string? CustomerCodeFrom = null, string? CustomerCodeTo = null,
    ReceiptBalanceSort Sort = ReceiptBalanceSort.Customer, bool OutstandingOnly = true, bool OverdueOnly = false, bool Subtotals = false);

/// <summary>
/// 入金残一覧。繰越方式では、古い請求書の残りは次の請求書に繰り越されるので、請求先ごとに「基準日までに締めた、いちばん新しい請求書」だけを対象にし、
/// その請求書の今回請求額から、請求後の入金を引いた入金残を出す。まだ請求書を作っていない請求先は、開始残高（前のシステムの請求残高）を請求額として扱う。
/// 請求後の入金は、請求書にまだ載せていない入金（入金日が締日以前でも、請求書を作ったあとに登録したものを含む）と、
/// 基準日より後に締めた請求書に載った入金（過去の基準日で見るとき）の合計で、取消の赤伝は引く。現金売りの入金は請求に載らないので含めない。
/// 請求していない売上は含まない（売掛金の残高は、売掛金残高一覧表を見る）。
/// 絞り込みと集計はすべてデータベースの問い合わせの中（EXISTS・結合・GROUP BY）で行い、Id の一覧を IN 句で渡さない。
/// </summary>
/// <param name="db">データベース。</param>
/// <param name="renderer">PDF を作る処理。</param>
public sealed class ReceiptBalanceListService(IAppDbContext db, IReceiptBalanceListRenderer renderer)
{
    /// <summary>一覧を作る。</summary>
    /// <param name="query">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧。</returns>
    /// <exception cref="DomainException">条件が正しくないとき。</exception>
    public async Task<ReceiptBalanceListModel> BuildAsync(ReceiptBalanceQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!Enum.IsDefined(query.Sort))
        {
            throw new DomainException("並びの指定が正しくありません。");
        }

        var targets = await ReportTargets.LoadAsync(db, query.StaffCode, query.CustomerCodeFrom, query.CustomerCodeTo, ct);
        var asOf = query.AsOf;
        var customers = targets.Filter(db.Customers.AsNoTracking());

        // 請求先ごとの、基準日までに締めた最新の請求書（同じ締日なら請求書番号の大きいもの。請求の締めと同じ決め方）。
        var latest = db.Invoices.AsNoTracking().Where(i => i.Status == InvoiceStatus.Issued && i.ClosingDate <= asOf
            && !db.Invoices.Any(o => o.CustomerId == i.CustomerId && o.Status == InvoiceStatus.Issued && o.ClosingDate <= asOf
                && (o.ClosingDate > i.ClosingDate || (o.ClosingDate == i.ClosingDate && string.Compare(o.InvoiceNumber, i.InvoiceNumber) > 0))));

        // まだ請求書を作っていない請求先の、有効な開始残高。
        var openings = db.OpeningBalances.AsNoTracking().Where(o => o.Status == OpeningBalanceStatus.Active && o.ClosingDate <= asOf
            && !db.Invoices.Any(i => i.CustomerId == o.CustomerId && i.Status == InvoiceStatus.Issued && i.ClosingDate <= asOf));

        var invoices = await (
            from i in latest
            join c in customers on i.CustomerId equals c.Id
            select new
            {
                c.Id, c.Code, c.Name, c.StaffEmployeeId, i.InvoiceNumber, i.ClosingDate, i.DueDate,
                i.PreviousAmount, i.ReceiptAmount, i.SalesAmount, i.TaxAmount,
                // ひとつ前の請求書の入金予定日（繰越分の期日超過を数えるため）。
                PreviousDue = db.Invoices
                    .Where(p => p.CustomerId == i.CustomerId && p.Status == InvoiceStatus.Issued
                        && (p.ClosingDate < i.ClosingDate || (p.ClosingDate == i.ClosingDate && string.Compare(p.InvoiceNumber, i.InvoiceNumber) < 0)))
                    .OrderByDescending(p => p.ClosingDate).ThenByDescending(p => p.InvoiceNumber)
                    .Select(p => (DateOnly?)p.DueDate).FirstOrDefault(),
            }).ToListAsync(ct);
        var openingRows = await (
            from o in openings
            join c in customers on o.CustomerId equals c.Id
            select new { c.Id, c.Code, c.Name, c.StaffEmployeeId, o.ClosingDate, o.BillingBalance, o.ReceivedAfterClosing }).ToListAsync(ct);

        // 請求先ごとの請求後の入金を、データベースで合計する。
        var received = await db.Receipts.AsNoTracking()
            .Where(r => r.SalesSlipId == null && r.ReceiptDate <= asOf && (r.InvoiceId == null || r.Invoice!.ClosingDate > asOf)
                && customers.Any(c => c.Id == r.CustomerId)
                && (latest.Any(i => i.CustomerId == r.CustomerId) || openings.Any(o => o.CustomerId == r.CustomerId)))
            .GroupBy(r => r.CustomerId)
            .Select(g => new { CustomerId = g.Key, Amount = g.Sum(r => r.Total) })
            .ToDictionaryAsync(g => g.CustomerId, g => g.Amount, ct);

        var rows = invoices.Select(i =>
        {
            var staff = targets.StaffById(i.StaffEmployeeId);
            // 今回請求額は Invoice.BilledAmount と同じ式（EF の問い合わせに入れられないので、ここで計算する）。
            var carriedOver = i.PreviousAmount - i.ReceiptAmount;
            var billed = carriedOver + i.SalesAmount + i.TaxAmount;
            var paid = received.GetValueOrDefault(i.Id);
            return new ReceiptBalanceRow(
                i.Code, i.Name, staff?.Code, staff?.Name, i.InvoiceNumber, i.ClosingDate, i.DueDate, billed, paid,
                OverdueDays(asOf, billed - paid, i.DueDate, Math.Max(0, carriedOver - paid), i.PreviousDue));
        }).Concat(openingRows.Select(o =>
        {
            var staff = targets.StaffById(o.StaffEmployeeId);
            return new ReceiptBalanceRow(
                o.Code, o.Name, staff?.Code, staff?.Name, string.Empty, o.ClosingDate, null, o.BillingBalance,
                o.ReceivedAfterClosing + received.GetValueOrDefault(o.Id), 0);
        }))
            .Where(r => !query.OutstandingOnly || r.Remaining != 0)
            .Where(r => !query.OverdueOnly || r.OverdueDays > 0);
        var ordered = query.Sort == ReceiptBalanceSort.Overdue
            ? rows.OrderByDescending(r => r.OverdueDays).ThenBy(r => r.CustomerCode, StringComparer.Ordinal)
            : rows.OrderBy(r => r.CustomerCode, StringComparer.Ordinal);

        var groups = ReportTargets.Group([.. ordered], r => (r.StaffCode, r.StaffName), query.Subtotals)
            .Select(g => new ReceiptBalanceGroup(g.Label, g.Rows))
            .ToList();
        var description = string.Join("　", new[]
        {
            targets.Description.Length == 0 ? null : targets.Description,
            query.OutstandingOnly ? "入金残があるもののみ" : null,
            query.OverdueOnly ? "入金予定日を過ぎたもののみ" : null,
        }.OfType<string>());
        return new ReceiptBalanceListModel(asOf, description, groups);
    }

    /// <summary>一覧を CSV にする。表計算ソフトで加工できるように、小計と合計の行は入れない。</summary>
    /// <param name="query">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>CSV の中身（BOM 付き UTF-8）。</returns>
    public async Task<byte[]> CreateCsvAsync(ReceiptBalanceQuery query, CancellationToken ct = default)
    {
        var model = await BuildAsync(query, ct);
        string[] header =
        [
            "基準日", "担当者コード", "担当者名", "請求先コード", "請求先名", "請求書番号", "締日", "入金予定日",
            "今回請求額", "請求後の入金額", "入金残", "期日超過日数",
        ];
        var lines = model.Rows.Select(r => (string[])
        [
            Csv.Date(model.AsOf), Csv.Text(r.StaffCode ?? string.Empty), Csv.Text(r.StaffName ?? string.Empty),
            Csv.Text(r.CustomerCode), Csv.Text(r.CustomerName), Csv.Text(r.InvoiceNumber), Csv.Date(r.ClosingDate), r.DueDate is { } due ? Csv.Date(due) : string.Empty,
            Csv.Amount(r.Billed), Csv.Amount(r.Received), Csv.Amount(r.Remaining), r.OverdueDays.ToString(CultureInfo.InvariantCulture),
        ]);
        return Csv.Write(new[] { header }.Concat(lines));
    }

    /// <summary>一覧を PDF にする。</summary>
    /// <param name="query">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>PDF の中身。</returns>
    public async Task<byte[]> CreatePdfAsync(ReceiptBalanceQuery query, CancellationToken ct = default)
        => renderer.Render(await BuildAsync(query, ct));

    /// <summary>
    /// 期日を過ぎた日数を求める。入金残がプラスのときだけ数え、①最新の請求書の入金予定日、
    /// ②繰越分（前回までの請求額）が入金されずに残っていれば、前回の請求書の入金予定日、のうち長い方を使う。
    /// </summary>
    /// <param name="asOf">基準日。</param>
    /// <param name="remaining">入金残。</param>
    /// <param name="dueDate">最新の請求書の入金予定日。</param>
    /// <param name="unpaidCarriedOver">請求後の入金を古い請求から充てても残る繰越分。</param>
    /// <param name="previousDueDate">ひとつ前の請求書の入金予定日（なければ null）。</param>
    /// <returns>期日を過ぎた日数（過ぎていなければ0）。</returns>
    private static int OverdueDays(DateOnly asOf, decimal remaining, DateOnly dueDate, decimal unpaidCarriedOver, DateOnly? previousDueDate)
    {
        if (remaining <= 0)
        {
            return 0;
        }

        static int Days(DateOnly asOf, DateOnly? due) => due is { } d && asOf > d ? asOf.DayNumber - d.DayNumber : 0;
        return Math.Max(Days(asOf, dueDate), unpaidCarriedOver > 0 ? Days(asOf, previousDueDate) : 0);
    }
}
