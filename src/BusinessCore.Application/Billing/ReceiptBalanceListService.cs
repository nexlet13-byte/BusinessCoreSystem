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
/// その請求書の今回請求額から、請求後の入金（締日の翌日から基準日まで）を引いた入金残を出す。
/// 請求していない売上は含まない（売掛金の残高は、売掛金残高一覧表を見る）。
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

        // 請求先ごとの、基準日までに締めた最新の請求書（同じ締日なら請求書番号の大きいもの。請求の締めと同じ決め方）。
        var latest = db.Invoices.AsNoTracking().Where(i => i.Status == InvoiceStatus.Issued && i.ClosingDate <= asOf
            && !db.Invoices.Any(o => o.CustomerId == i.CustomerId && o.Status == InvoiceStatus.Issued && o.ClosingDate <= asOf
                && (o.ClosingDate > i.ClosingDate || (o.ClosingDate == i.ClosingDate && string.Compare(o.InvoiceNumber, i.InvoiceNumber) > 0))));
        if (targets.CustomerIds is { } ids)
        {
            var idList = ids.ToList();
            latest = latest.Where(i => idList.Contains(i.CustomerId));
        }

        var invoices = await latest.Select(i => new
        {
            i.CustomerId, i.InvoiceNumber, i.ClosingDate, i.DueDate, i.PreviousAmount, i.ReceiptAmount, i.SalesAmount, i.TaxAmount,
        }).ToListAsync(ct);

        var customerIds = invoices.Select(i => i.CustomerId).ToList();
        var received = await ReceivedAfterAsync(customerIds, invoices.Count == 0 ? asOf : invoices.Min(i => i.ClosingDate), asOf, ct);
        var customers = await db.Customers.AsNoTracking().Where(c => customerIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);

        var rows = invoices.Select(i =>
        {
            var customer = customers[i.CustomerId];
            var staff = targets.StaffOf(customer);
            var billed = i.PreviousAmount - i.ReceiptAmount + i.SalesAmount + i.TaxAmount;
            var paid = received.Where(r => r.CustomerId == i.CustomerId && (!r.Invoiced || r.Date > i.ClosingDate)).Sum(r => r.Amount);
            var overdue = billed - paid > 0 && asOf > i.DueDate ? asOf.DayNumber - i.DueDate.DayNumber : 0;
            return new ReceiptBalanceRow(
                customer.Code, customer.Name, staff?.Code, staff?.Name, i.InvoiceNumber, i.ClosingDate, i.DueDate, billed, paid, overdue);
        })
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
            Csv.Text(r.CustomerCode), Csv.Text(r.CustomerName), Csv.Text(r.InvoiceNumber), Csv.Date(r.ClosingDate), Csv.Date(r.DueDate),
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
    /// 請求書を作ったあとの入金を読む。入金日が最も古い締日より後のもの、または請求書にまだ載せていないもの（締日までの入金を、あとから登録した分）。
    /// 現金売りの入金は、請求に載らないので読まない。取消の赤伝はマイナスの金額で入っている。
    /// </summary>
    /// <param name="customerIds">請求先の Id。</param>
    /// <param name="earliestClosing">対象の請求書のうち、最も古い締日。</param>
    /// <param name="asOf">基準日。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>入金。</returns>
    private async Task<List<ReceivedItem>> ReceivedAfterAsync(
        IReadOnlyCollection<int> customerIds, DateOnly earliestClosing, DateOnly asOf, CancellationToken ct)
    {
        var ids = customerIds.ToList();
        return await db.Receipts.AsNoTracking()
            .Where(r => ids.Contains(r.CustomerId) && r.SalesSlipId == null && r.ReceiptDate <= asOf
                && (r.InvoiceId == null || r.ReceiptDate > earliestClosing))
            .Select(r => new ReceivedItem(r.CustomerId, r.ReceiptDate, r.InvoiceId != null, r.Total))
            .ToListAsync(ct);
    }

    /// <summary>請求書のあとの入金1件。</summary>
    /// <param name="CustomerId">請求先の Id。</param>
    /// <param name="Date">入金日。</param>
    /// <param name="Invoiced">請求書に載せた入金か。</param>
    /// <param name="Amount">金額（取消の赤伝はマイナス）。</param>
    private sealed record ReceivedItem(int CustomerId, DateOnly Date, bool Invoiced, decimal Amount);
}
