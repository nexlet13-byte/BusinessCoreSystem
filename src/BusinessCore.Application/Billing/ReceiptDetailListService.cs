using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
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
/// 現金売りの入金（売上と同時に登録した入金）も含める（入金残一覧は、請求に載らないので含めない）。
/// 並びによって、請求先や区分ごとの小計を付ける。区分は、区分の扱い（振込・現金・手数料など）で絞り、まとめる。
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

        if (query.Behavior is { } behavior && (!Enum.IsDefined(behavior) || !behavior.IsReceipt()))
        {
            throw new DomainException("入金の区分を指定してください。");
        }

        var targets = await ReportTargets.LoadAsync(db, query.StaffCode, query.CustomerCodeFrom, query.CustomerCodeTo, ct);
        var rows = await LoadRowsAsync(query, targets, ct);

        // 区分の扱いごとの、区分マスタのコードがいちばん小さい区分（条件の表示と、区分別の並びに使う）。
        var categories = (await db.LineCategories.AsNoTracking().Where(c => c.SlipKind == SlipKind.Receipt)
            .Select(c => new { c.Behavior, c.Code, c.Name }).ToListAsync(ct))
            .GroupBy(c => c.Behavior)
            .ToDictionary(g => g.Key, g => g.OrderBy(c => c.Code, StringComparer.Ordinal).Select(c => (c.Code, c.Name)).First());
        var description = string.Join("　", new[]
        {
            targets.Description.Length == 0 ? null : targets.Description,
            query.Behavior is { } selected ? $"区分：{(CategoryLabel(selected, categories))}" : null,
        }.OfType<string>());
        return new ReceiptDetailListModel(query.From, query.To, description, query.Sort, Arrange(rows, query.Sort, categories), Totals(rows));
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
            "入金日", "入金番号", "行", "請求先コード", "請求先名", "担当者コード", "担当者名", "区分", "金額", "銀行口座", "請求書番号", "備考",
        ];
        var lines = model.Entries.Where(e => e.Line is not null).Select(e => e.Line!).Select(l => (string[])
        [
            Csv.Date(l.Date), Csv.Text(l.ReceiptNumber), l.LineNo.ToString(CultureInfo.InvariantCulture),
            Csv.Text(l.CustomerCode), Csv.Text(l.CustomerName), Csv.Text(l.StaffCode), Csv.Text(l.StaffName), Csv.Text(l.Category), Csv.Amount(l.Amount),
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
    /// <param name="targets">請求先の絞り込み（EXISTS に使う問い合わせと、担当者の表示）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>明細。</returns>
    private async Task<List<ReceiptDetailLine>> LoadRowsAsync(ReceiptDetailListQuery query, ReportTargets targets, CancellationToken ct)
    {
        var scope = targets.Scope(db.Customers);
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


        // 口座は、銀行（支店）の名称と一緒に1つの問い合わせにして、左結合する。
        var bankAccounts = from a in db.BankAccounts.AsNoTracking()
                           join b in db.BankBranches.AsNoTracking() on a.BankBranchId equals b.Id
                           select new { a.Id, a.Code, b.BankName, b.BranchName, a.DepositType, a.AccountNumber };
        var loaded = await (
            from x in lines
            join c in db.Customers.AsNoTracking() on x.Receipt.CustomerId equals c.Id
            join a in bankAccounts on x.Line.BankAccountId equals (int?)a.Id into accounts
            from account in accounts.DefaultIfEmpty()
            join i in db.Invoices.AsNoTracking() on x.Receipt.InvoiceId equals (int?)i.Id into invoices
            from invoice in invoices.DefaultIfEmpty()
            select new
            {
                x.Receipt.Id, x.Receipt.ReceiptDate, x.Receipt.ReceiptNumber, x.Line.LineNo, CustomerCode = c.Code, CustomerName = c.Name,
                c.StaffEmployeeId, x.Line.Behavior, x.Line.CategoryName, x.Line.Amount, LineNote = x.Line.Note, ReceiptNote = x.Receipt.Note,
                IsReversal = x.Receipt.ReversalOfId != null, x.Receipt.IsReversed,
                AccountCode = account == null ? null : account.Code, BankName = account == null ? null : account.BankName,
                BranchName = account == null ? null : account.BranchName, DepositType = account == null ? (DepositType?)null : account.DepositType,
                AccountNumber = account == null ? null : account.AccountNumber, InvoiceNumber = invoice == null ? null : invoice.InvoiceNumber,
            }).ToListAsync(ct);

        return loaded.Select(l =>
        {
            var staff = targets.StaffById(l.StaffEmployeeId);
            return new ReceiptDetailLine(
                l.Id, l.ReceiptDate, l.ReceiptNumber, l.LineNo, l.CustomerCode, l.CustomerName, staff?.Code ?? string.Empty, staff?.Name ?? string.Empty,
                l.Behavior, l.CategoryName, l.Amount,
                l.AccountCode is null
                    ? string.Empty
                    : ReceiptService.BankAccountLabel(l.AccountCode, l.BankName!, l.BranchName!, l.DepositType!.Value, l.AccountNumber!),
                l.InvoiceNumber ?? string.Empty, Note(l.LineNote, l.ReceiptNote, l.IsReversal, l.IsReversed));
        }).ToList();
    }

    /// <summary>明細と小計を、並びの順に並べる。</summary>
    /// <param name="rows">明細。</param>
    /// <param name="sort">並び。</param>
    /// <param name="categories">区分の扱いごとの、区分マスタのコードと名称（区分別の並びと見出しに使う。マスタにない扱いは最後）。</param>
    /// <returns>明細の行と小計の行。</returns>
    private static List<ReceiptDetailEntry> Arrange(List<ReceiptDetailLine> rows, ReceiptDetailSort sort, Dictionary<LineBehavior, (string Code, string Name)> categories)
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
                // 区分の扱いでまとめる。見出しは、区分マスタの今の名称（なければ扱いの名前）にして、明細の区分の列（登録した時点の名称）とは別にする。
                foreach (var category in rows.GroupBy(r => r.Behavior)
                    .OrderBy(g => categories.TryGetValue(g.Key, out var found) ? found.Code : "\uFFFF", StringComparer.Ordinal).ThenBy(g => (int)g.Key))
                {
                    AddDetails(category);
                    entries.Add(new ReceiptDetailEntry(null, $"{CategoryLabel(category.Key, categories)}　小計", Totals([.. category])));
                }

                break;
        }

        return entries;
    }

    /// <summary>区分の扱いの表示名。区分マスタの今の名称（同じ扱いの区分が複数あればコードがいちばん小さいもの）。マスタになければ扱いの名前。</summary>
    /// <param name="behavior">区分の扱い。</param>
    /// <param name="categories">区分の扱いごとの、区分マスタのコードと名称。</param>
    /// <returns>表示名。</returns>
    private static string CategoryLabel(LineBehavior behavior, Dictionary<LineBehavior, (string Code, string Name)> categories)
        => categories.TryGetValue(behavior, out var found)
            ? found.Name
            : typeof(LineBehavior).GetField(behavior.ToString())?.GetCustomAttribute<DisplayAttribute>()?.Name ?? behavior.ToString();

    /// <summary>明細を合計する。</summary>
    /// <param name="rows">明細。</param>
    /// <returns>合計。</returns>
    private static ReceiptDetailTotals Totals(List<ReceiptDetailLine> rows) => new(rows.Count, rows.Sum(r => r.Amount));

    /// <summary>備考（赤伝・取消済の印、明細の備考、入金の備考）。現金売りの入金は、入金の備考に「現金売り 売上伝票 …」が入っているので、印は付けない。</summary>
    /// <param name="lineNote">明細の備考。</param>
    /// <param name="receiptNote">入金の備考。</param>
    /// <param name="isReversal">取消の赤伝か。</param>
    /// <param name="isReversed">取り消された元の入金か。</param>
    /// <returns>備考。</returns>
    private static string Note(string? lineNote, string? receiptNote, bool isReversal, bool isReversed)
        => string.Join(" ", new[]
        {
            isReversal ? "赤伝" : null,
            isReversed ? "取消済" : null,
            string.IsNullOrWhiteSpace(lineNote) ? null : lineNote,
            string.IsNullOrWhiteSpace(receiptNote) ? null : receiptNote,
        }.OfType<string>());
}
