using System.Globalization;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Reports;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Billing;

/// <summary>請求一覧表の条件。</summary>
/// <param name="From">締日の開始。</param>
/// <param name="To">締日の終了。</param>
/// <param name="StaffCode">営業担当者の社員コード（指定なしは全員）。</param>
/// <param name="CustomerCodeFrom">請求先コードの開始。</param>
/// <param name="CustomerCodeTo">請求先コードの終了。</param>
/// <param name="Subtotals">担当者ごとに小計を出すか。</param>
/// <param name="ExcludeZero">今回請求額が0円以下の請求先を除くか（繰越を表示するとき）。</param>
/// <param name="HideCarryOver">繰越を表示しないか。期間分の売上だけを出し、売上のない請求書は省く。</param>
public sealed record InvoiceSummaryQuery(
    DateOnly From, DateOnly To, string? StaffCode = null, string? CustomerCodeFrom = null, string? CustomerCodeTo = null,
    bool Subtotals = false, bool ExcludeZero = false, bool HideCarryOver = false);

/// <summary>締日の範囲の請求書を、請求先ごとに締めた順に並べた一覧表を作る。</summary>
/// <param name="db">データベース。</param>
/// <param name="renderer">PDF を作る処理。</param>
public sealed class InvoiceSummaryService(IAppDbContext db, IInvoiceSummaryRenderer renderer)
{
    /// <summary>一覧表の内容を作る。</summary>
    /// <param name="query">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧表。</returns>
    public async Task<InvoiceSummaryModel> BuildAsync(InvoiceSummaryQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.From > query.To)
        {
            throw new DomainException("締日の開始は、終了以前の日付にしてください。");
        }

        var targets = await ReportTargets.LoadAsync(db, query.StaffCode, query.CustomerCodeFrom, query.CustomerCodeTo, ct);
        var invoices = await (
            from i in db.Invoices.AsNoTracking()
            join c in db.Customers.AsNoTracking() on i.CustomerId equals c.Id
            where i.Status == InvoiceStatus.Issued && i.ClosingDate >= query.From && i.ClosingDate <= query.To
            select new { Invoice = i, Customer = c }).ToListAsync(ct);

        var rows = invoices
            .Where(x => targets.Matches(x.Customer))
            .OrderBy(x => x.Customer.Code, StringComparer.Ordinal)
            .ThenBy(x => x.Invoice.ClosingDate)
            .ThenBy(x => x.Invoice.InvoiceNumber, StringComparer.Ordinal)
            .Select(x =>
            {
                var staff = targets.StaffOf(x.Customer);
                var i = x.Invoice;
                return new InvoiceSummaryRow(
                    i.Id, x.Customer.Code, x.Customer.Name, staff?.Code, staff?.Name, i.ClosingDate, i.InvoiceNumber,
                    i.PreviousAmount, i.ReceiptAmount, i.SalesAmount, i.TaxAmount, i.BilledAmount, i.DueDate, i.MigrationSales);
            })
            .ToList();

        // 途中の行だけを除くと合計が合わなくなるので、最後の請求書で判定して、請求先の行をまとめて除く。
        // 繰越を表示しないときは今回請求額を出さないので、代わりに売上のない請求書を省く。
        if (query.HideCarryOver)
        {
            rows = rows.Where(r => r.Sales != 0 || r.Tax != 0).ToList();
        }
        else if (query.ExcludeZero)
        {
            rows = rows.GroupBy(r => r.CustomerCode).Where(g => g.Last().Billed > 0).SelectMany(g => g).ToList();
        }

        var groups = ReportTargets.Group(rows, r => (r.StaffCode, r.StaffName), query.Subtotals)
            .Select(g => new InvoiceSummaryGroup(g.Label, g.Rows))
            .ToList();
        return new InvoiceSummaryModel(query.From, query.To, targets.Description, groups, !query.HideCarryOver);
    }

    /// <summary>一覧表を CSV にする。表計算ソフトで加工できるように、小計と合計の行は入れない。</summary>
    /// <param name="query">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>CSV の中身。</returns>
    public async Task<byte[]> CreateCsvAsync(InvoiceSummaryQuery query, CancellationToken ct = default)
    {
        var model = await BuildAsync(query, ct);
        // 繰越を表示しないときは、繰越に関わる列の代わりに、期間分の売上（税込）を出す。
        var carry = model.ShowsCarryOver;
        string[] header =
        [
            "締日", "担当者コード", "担当者名", "請求先コード", "請求先名", "請求番号",
            .. carry ? (string[])["前回請求額", "入金額", "繰越額"] : [],
            "売上（税抜）", "消費税", carry ? "今回請求額" : "売上（税込）", "入金予定日", "うち移行前の売上（税込）",
        ];
        var lines = model.Groups.SelectMany(g => g.Rows).Select(r => (string[])
        [
            Date(r.ClosingDate), Csv.Text(r.StaffCode ?? ""), Csv.Text(r.StaffName ?? ""), Csv.Text(r.CustomerCode),
            Csv.Text(r.CustomerName), Csv.Text(r.InvoiceNumber),
            .. carry ? (string[])[Number(r.Previous), Number(r.Receipts), Number(r.CarriedOver)] : [],
            Number(r.Sales), Number(r.Tax), Number(carry ? r.Billed : r.SalesWithTax), Date(r.DueDate), Number(r.MigrationSales),
        ]);
        return Csv.Write(new[] { header }.Concat(lines));
    }

    /// <summary>一覧表を PDF にする。</summary>
    /// <param name="query">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>PDF の中身。</returns>
    public async Task<byte[]> CreatePdfAsync(InvoiceSummaryQuery query, CancellationToken ct = default)
        => renderer.Render(await BuildAsync(query, ct));

    /// <summary>CSV に書く日付。</summary>
    /// <param name="date">日付。</param>
    /// <returns>yyyy/MM/dd の文字列。</returns>
    private static string Date(DateOnly date) => date.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);

    /// <summary>CSV に書く金額（区切り記号を付けない）。</summary>
    /// <param name="value">金額。</param>
    /// <returns>数値の文字列。</returns>
    private static string Number(decimal value) => value.ToString("0", CultureInfo.InvariantCulture);
}
