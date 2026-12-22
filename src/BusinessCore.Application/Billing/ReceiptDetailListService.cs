using System.Globalization;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Reports;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Billing;

/// <summary>入金明細一覧の条件。</summary>
/// <param name="From">入金日の開始。</param>
/// <param name="To">入金日の終了。</param>
/// <param name="Sort">並び。</param>
/// <param name="StaffCode">営業担当者の社員コード（得意先マスタの今の担当者。指定なしは全員）。</param>
/// <param name="CustomerCodeFrom">請求先コードの開始。</param>
/// <param name="CustomerCodeTo">請求先コードの終了。</param>
/// <param name="Behavior">区分の扱い（指定なしは全区分）。入金の区分でなければエラー。</param>
public sealed record ReceiptDetailListQuery(
    DateOnly From, DateOnly To, ReceiptDetailSort Sort = ReceiptDetailSort.Date,
    string? StaffCode = null, string? CustomerCodeFrom = null, string? CustomerCodeTo = null, LineBehavior? Behavior = null);

/// <summary>
/// 入金明細一覧。入金日の期間の入金の明細を、1明細1行で並べる。取消の赤伝（マイナス）と、取り消された元の入金も出す。
/// 並びによって、請求先や区分ごとの小計を付ける。
/// </summary>
/// <param name="db">データベース。</param>
/// <param name="renderer">PDF を作る処理。</param>
public sealed class ReceiptDetailListService(IAppDbContext db, IReceiptDetailListRenderer renderer)
{
    /// <summary>一覧を作る。</summary>
    /// <param name="query">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧。</returns>
    public async Task<ReceiptDetailListModel> BuildAsync(ReceiptDetailListQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.From > query.To)
        {
            throw new DomainException("入金日の開始は、終了以前の日付にしてください。");
        }

        if (!Enum.IsDefined(query.Sort))
        {
            throw new DomainException("並びの指定が正しくありません。");
        }

        if (query.Behavior is { } behavior && !behavior.IsReceipt())
        {
            throw new DomainException("入金の区分を指定してください。");
        }

        var targets = await ReportTargets.LoadAsync(db, query.StaffCode, query.CustomerCodeFrom, query.CustomerCodeTo, ct);
        var rows = await LoadRowsAsync(query, targets.Scope(db.Customers), ct);
        var categoryName = query.Behavior is { } selected
            ? await db.LineCategories.AsNoTracking().Where(c => c.SlipKind == SlipKind.Receipt && c.Behavior == selected)
                .OrderBy(c => c.Code).Select(c => c.Name).FirstOrDefaultAsync(ct)
            : null;
        var description = string.Join("　", new[]
        {
            targets.Description.Length == 0 ? null : targets.Description,
            categoryName is null ? null : $"区分：{categoryName}",
        }.OfType<string>());
        return new ReceiptDetailListModel(query.From, query.To, description, query.Sort, Arrange(rows, query.Sort), Totals(rows));
    }

    /// <summary>一覧を CSV にする。表計算ソフトで加工できるように、請求先のコードと名称を別の列にして、小計・合計の行は入れない。</summary>
    /// <param name="query">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>CSV の中身（BOM 付き UTF-8）。</returns>
    public async Task<byte[]> CreateCsvAsync(ReceiptDetailListQuery query, CancellationToken ct = default)
    {
        var model = await BuildAsync(query, ct);
        string[] header =
        [
            "入金日", "入金番号", "行", "請求先コード", "請求先名", "区分", "金額", "銀行口座", "請求書番号", "備考",
        ];
        var lines = model.Entries.Where(e => e.Line is not null).Select(e => e.Line!).Select(l => (string[])
        [
            Csv.Date(l.Date), Csv.Text(l.ReceiptNumber), l.LineNo.ToString(CultureInfo.InvariantCulture),
            Csv.Text(l.CustomerCode), Csv.Text(l.CustomerName), Csv.Text(l.Category), Csv.Amount(l.Amount),
            Csv.Text(l.BankAccount), Csv.Text(l.InvoiceNumber), Csv.Text(l.Note),
        ]);
        return Csv.Write(new[] { header }.Concat(lines));
    }

    /// <summary>一覧を PDF にする。</summary>
    /// <param name="query">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>PDF の中身。</returns>
    public async Task<byte[]> CreatePdfAsync(ReceiptDetailListQuery query, CancellationToken ct = default)
        => renderer.Render(await BuildAsync(query, ct));

    /// <summary>条件に合う入金の明細を読む。請求先・口座・請求書の名称は、本体の問い合わせの結合で一緒に読む（Id の一覧を IN 句で渡さない）。</summary>
    /// <param name="query">条件。</param>
    /// <param name="scope">条件に合う請求先の問い合わせ（EXISTS に使う）。指定なしは null。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>明細。</returns>
    private async Task<List<ReceiptDetailLine>> LoadRowsAsync(ReceiptDetailListQuery query, IQueryable<Customer>? scope, CancellationToken ct)
    {
        var from = query.From;
        var to = query.To;
        var receipts = db.Receipts.AsNoTracking().Where(r => r.ReceiptDate >= from && r.ReceiptDate <= to);
        if (scope is not null)
        {
            receipts = receipts.Where(r => scope.Any(c => c.Id == r.CustomerId));
        }

        var lines = from r in receipts
                    from l in r.Lines
                    select new { Receipt = r, Line = l };
        if (query.Behavior is { } behavior)
        {
            lines = lines.Where(x => x.Line.Behavior == behavior);
        }

        var loaded = await (
            from x in lines
            join c in db.Customers.AsNoTracking() on x.Receipt.CustomerId equals c.Id
            join a in db.BankAccounts.AsNoTracking() on x.Line.BankAccountId equals (int?)a.Id into accounts
            from account in accounts.DefaultIfEmpty()
            join b in db.BankBranches.AsNoTracking() on (account == null ? 0 : account.BankBranchId) equals b.Id into branches
            from branch in branches.DefaultIfEmpty()
            join i in db.Invoices.AsNoTracking() on x.Receipt.InvoiceId equals (int?)i.Id into invoices
            from invoice in invoices.DefaultIfEmpty()
            select new
            {
                x.Receipt.Id, x.Receipt.ReceiptDate, x.Receipt.ReceiptNumber, x.Line.LineNo, CustomerCode = c.Code, CustomerName = c.Name,
                x.Line.Behavior, x.Line.CategoryName, x.Line.Amount, LineNote = x.Line.Note, ReceiptNote = x.Receipt.Note,
                IsReversal = x.Receipt.ReversalOfId != null, x.Receipt.IsReversed, IsCashSale = x.Receipt.SalesSlipId != null,
                AccountCode = account == null ? null : account.Code, BankName = branch == null ? null : branch.BankName,
                BranchName = branch == null ? null : branch.BranchName, InvoiceNumber = invoice == null ? null : invoice.InvoiceNumber,
            }).ToListAsync(ct);

        return loaded.Select(l => new ReceiptDetailLine(
            l.Id, l.ReceiptDate, l.ReceiptNumber, l.LineNo, l.CustomerCode, l.CustomerName, l.Behavior, l.CategoryName, l.Amount,
            l.AccountCode is null ? string.Empty : $"{l.AccountCode} {l.BankName} {l.BranchName}", l.InvoiceNumber ?? string.Empty,
            Note(l.LineNote, l.ReceiptNote, l.IsReversal, l.IsReversed, l.IsCashSale))).ToList();
    }

    /// <summary>明細と小計を、並びの順に並べる。</summary>
    /// <param name="rows">明細。</param>
    /// <param name="sort">並び。</param>
    /// <returns>明細の行と小計の行。</returns>
    private static List<ReceiptDetailEntry> Arrange(List<ReceiptDetailLine> rows, ReceiptDetailSort sort)
    {
        var entries = new List<ReceiptDetailEntry>();

        // 明細の行を、入金日・入金番号・行の順に足す。
        void AddDetails(IEnumerable<ReceiptDetailLine> group)
            => entries.AddRange(group.OrderBy(r => r.Date).ThenBy(r => r.ReceiptNumber, StringComparer.Ordinal).ThenBy(r => r.LineNo)
                .Select(r => new ReceiptDetailEntry(r, string.Empty, null)));

        switch (sort)
        {
            case ReceiptDetailSort.Date:
                AddDetails(rows);
                break;
            case ReceiptDetailSort.Customer:
                foreach (var customer in rows.GroupBy(r => r.CustomerCode).OrderBy(g => g.Key, StringComparer.Ordinal))
                {
                    AddDetails(customer);
                    entries.Add(new ReceiptDetailEntry(null, $"{customer.First().Customer}　小計", Totals([.. customer])));
                }

                break;
            default:
                foreach (var category in rows.GroupBy(r => r.Behavior).OrderBy(g => (int)g.Key))
                {
                    AddDetails(category);
                    entries.Add(new ReceiptDetailEntry(null, $"{category.First().Category}　小計", Totals([.. category])));
                }

                break;
        }

        return entries;
    }

    /// <summary>明細を合計する。</summary>
    /// <param name="rows">明細。</param>
    /// <returns>合計。</returns>
    private static ReceiptDetailTotals Totals(List<ReceiptDetailLine> rows) => new(rows.Count, rows.Sum(r => r.Amount));

    /// <summary>備考（明細の備考、入金の備考、赤伝・取消済・現金売り）。</summary>
    /// <param name="lineNote">明細の備考。</param>
    /// <param name="receiptNote">入金の備考。</param>
    /// <param name="isReversal">取消の赤伝か。</param>
    /// <param name="isReversed">取り消された元の入金か。</param>
    /// <param name="isCashSale">現金売りの入金か。</param>
    /// <returns>備考。</returns>
    private static string Note(string? lineNote, string? receiptNote, bool isReversal, bool isReversed, bool isCashSale)
        => string.Join(" ", new[]
        {
            isReversal ? "赤伝" : null,
            isReversed ? "取消済" : null,
            isCashSale ? "現金売り" : null,
            string.IsNullOrWhiteSpace(lineNote) ? null : lineNote,
            string.IsNullOrWhiteSpace(receiptNote) ? null : receiptNote,
        }.OfType<string>());
}
