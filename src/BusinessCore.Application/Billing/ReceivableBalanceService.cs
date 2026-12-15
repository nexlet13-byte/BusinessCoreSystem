using System.Globalization;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Reports;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Billing;

/// <summary>売掛金残高一覧表の条件。</summary>
/// <param name="Month">対象の月の初日。</param>
/// <param name="StaffCode">営業担当者の社員コード（指定なしは全員）。</param>
/// <param name="CustomerCodeFrom">請求先コードの開始。</param>
/// <param name="CustomerCodeTo">請求先コードの終了。</param>
/// <param name="Subtotals">担当者ごとに小計を出すか。</param>
public sealed record ReceivableBalanceQuery(
    DateOnly Month, string? StaffCode = null, string? CustomerCodeFrom = null, string? CustomerCodeTo = null, bool Subtotals = false);

/// <summary>
/// 請求先ごとの、月の売掛金の動きを集計する。残高は仕訳の売掛金から求めるので、合計は試算表の売掛金と一致する。
/// </summary>
/// <param name="db">データベース。</param>
/// <param name="renderer">PDF を作る処理。</param>
public sealed class ReceivableBalanceService(IAppDbContext db, IReceivableBalanceRenderer renderer)
{
    /// <summary>担当者がない請求先の見出し。</summary>
    private const string NoStaff = "担当者なし";

    /// <summary>一覧表の内容を作る。</summary>
    /// <param name="query">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧表。</returns>
    public async Task<ReceivableBalanceModel> BuildAsync(ReceivableBalanceQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var start = new DateOnly(query.Month.Year, query.Month.Month, 1);
        var end = new DateOnly(start.Year, start.Month, DateTime.DaysInMonth(start.Year, start.Month));
        var from = Normalize(query.CustomerCodeFrom);
        var to = Normalize(query.CustomerCodeTo);
        var staffCode = Normalize(query.StaffCode);
        var staff = staffCode is null
            ? null
            : await db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Code == staffCode, ct)
                ?? throw new DomainException($"社員コード「{staffCode}」の社員がありません。");

        var amounts = new Dictionary<int, ReceivableAmounts>();
        void Add(int customerId, Func<ReceivableAmounts, ReceivableAmounts> change)
            => amounts[customerId] = change(amounts.GetValueOrDefault(customerId) ?? new ReceivableAmounts());

        await AddJournalsAsync(start, end, Add, ct);
        await AddReceiptsAsync(start, end, Add, ct);
        await AddUnbilledAsync(end, Add, ct);

        var ids = amounts.Where(a => !a.Value.IsEmpty).Select(a => a.Key).ToList();
        var customers = await db.Customers.AsNoTracking().Where(c => ids.Contains(c.Id)).ToListAsync(ct);
        var employees = await db.Employees.AsNoTracking().ToDictionaryAsync(e => e.Id, ct);

        var rows = customers
            .Where(c => (from is null || string.CompareOrdinal(c.Code, from) >= 0)
                && (to is null || string.CompareOrdinal(c.Code, to) <= 0)
                && (staff is null || c.StaffEmployeeId == staff.Id))
            .OrderBy(c => c.Code, StringComparer.Ordinal)
            .Select(c =>
            {
                var owner = c.StaffEmployeeId is { } id ? employees.GetValueOrDefault(id) : null;
                return new ReceivableBalanceRow(c.Code, c.Name, owner?.Code, owner?.Name, amounts[c.Id]);
            })
            .ToList();

        // 担当者は社員コードの順に並べ、担当者なしを最後にする。
        IReadOnlyList<ReceivableBalanceGroup> groups = query.Subtotals
            ? rows.GroupBy(r => (r.StaffCode, r.StaffName))
                .OrderBy(g => g.Key.StaffCode is null)
                .ThenBy(g => g.Key.StaffCode, StringComparer.Ordinal)
                .Select(g => new ReceivableBalanceGroup(
                    g.Key.StaffCode is null ? NoStaff : $"{g.Key.StaffCode} {g.Key.StaffName}", g.ToList()))
                .ToList()
            : [new ReceivableBalanceGroup(null, rows)];

        var conditions = new List<string>();
        if (staff is not null)
        {
            conditions.Add($"担当者：{staff.Code} {staff.Name}");
        }

        if (from is not null || to is not null)
        {
            conditions.Add($"請求先コード：{from}〜{to}");
        }

        return new ReceivableBalanceModel(start, string.Join("　", conditions), groups);
    }

    /// <summary>一覧表を CSV にする。表計算ソフトで加工できるように、小計と合計の行は入れない。</summary>
    /// <param name="query">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>CSV の中身。</returns>
    public async Task<byte[]> CreateCsvAsync(ReceivableBalanceQuery query, CancellationToken ct = default)
    {
        var model = await BuildAsync(query, ct);
        var month = model.Month.ToString("yyyy/MM", CultureInfo.InvariantCulture);
        string[] header =
        [
            "年月", "担当者コード", "担当者名", "請求先コード", "請求先名", "前月末残高", "当月売上（税抜）", "消費税",
            "入金：現金・振込", "入金：手形・電債", "入金：相殺", "入金：手数料", "入金：値引・割引", "入金：その他",
            "入金計", "当月末残高", "うち未請求",
        ];
        var lines = model.Groups.SelectMany(g => g.Rows).Select(r =>
        {
            var a = r.Amounts;
            decimal[] values =
            [
                a.Previous, a.Sales, a.Tax, a.CashReceipts, a.NoteReceipts, a.OffsetReceipts, a.FeeReceipts,
                a.DiscountReceipts, a.OtherReceipts, a.ReceiptTotal, a.Balance, a.Unbilled,
            ];
            return new[] { month, Csv.Text(r.StaffCode ?? ""), Csv.Text(r.StaffName ?? ""), Csv.Text(r.CustomerCode), Csv.Text(r.CustomerName) }
                .Concat(values.Select(v => v.ToString("0", CultureInfo.InvariantCulture)));
        });
        return Csv.Write(new[] { header.AsEnumerable() }.Concat(lines));
    }

    /// <summary>一覧表を PDF にする。</summary>
    /// <param name="query">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>PDF の中身。</returns>
    public async Task<byte[]> CreatePdfAsync(ReceivableBalanceQuery query, CancellationToken ct = default)
        => renderer.Render(await BuildAsync(query, ct));

    /// <summary>コードの前後の空白を除き、大文字にする。空なら null。</summary>
    /// <param name="code">入力されたコード。</param>
    /// <returns>そろえたコード。</returns>
    private static string? Normalize(string? code)
        => string.IsNullOrWhiteSpace(code) ? null : code.Trim().ToUpperInvariant();

    /// <summary>
    /// 仕訳の売掛金から、前月末残高と当月の売上・消費税を集計する。
    /// 開始残高の仕訳は売上ではないので前月末残高に入れる。入金の仕訳は、入金の明細から別に集計する。
    /// </summary>
    /// <param name="start">月の初日。</param>
    /// <param name="end">月末。</param>
    /// <param name="add">請求先の金額を足す処理。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task AddJournalsAsync(
        DateOnly start, DateOnly end, Action<int, Func<ReceivableAmounts, ReceivableAmounts>> add, CancellationToken ct)
    {
        var receivableId = await AccountIdAsync(SystemAccountCodes.AccountsReceivable, ct);
        var taxId = await AccountIdAsync(SystemAccountCodes.ProvisionalTaxReceived, ct);

        var previous = await (
            from entry in db.JournalEntries
            where entry.EntryDate < start
            from line in entry.Lines
            where line.AccountId == receivableId && line.CustomerId != null
            group line by line.CustomerId into g
            select new { CustomerId = g.Key!.Value, Balance = g.Sum(l => l.Debit - l.Credit) }).ToListAsync(ct);
        foreach (var p in previous)
        {
            add(p.CustomerId, a => a with { Previous = a.Previous + p.Balance });
        }

        var lines = await (
            from entry in db.JournalEntries
            where entry.EntryDate >= start && entry.EntryDate <= end && entry.Lines.Any(l => l.AccountId == receivableId)
            from line in entry.Lines
            where line.AccountId == receivableId || line.AccountId == taxId
            select new { EntryId = entry.Id, line.AccountId, line.CustomerId, line.Debit, line.Credit }).ToListAsync(ct);

        var openings = await db.OpeningBalances.AsNoTracking()
            .Select(o => new { o.JournalEntryId, o.CancelJournalEntryId }).ToListAsync(ct);
        var openingEntries = openings.SelectMany(o => new[] { o.JournalEntryId, o.CancelJournalEntryId }).OfType<int>().ToHashSet();
        var receiptEntries = (await db.Receipts
            .Where(r => r.ReceiptDate >= start && r.ReceiptDate <= end && r.JournalEntryId != null)
            .Select(r => r.JournalEntryId!.Value).ToListAsync(ct)).ToHashSet();

        foreach (var entry in lines.GroupBy(l => l.EntryId).Where(g => !receiptEntries.Contains(g.Key)))
        {
            var tax = entry.Where(l => l.AccountId == taxId).Sum(l => l.Credit - l.Debit);
            foreach (var line in entry.Where(l => l.AccountId == receivableId && l.CustomerId != null))
            {
                var amount = line.Debit - line.Credit;
                add(line.CustomerId!.Value, openingEntries.Contains(entry.Key)
                    ? a => a with { Previous = a.Previous + amount }
                    : a => a with { Sales = a.Sales + amount - tax, Tax = a.Tax + tax });
            }
        }
    }

    /// <summary>入金の明細を、区分の列に分けて集計する。取消の赤伝はマイナスの明細を持つので、そのまま足す。</summary>
    /// <param name="start">月の初日。</param>
    /// <param name="end">月末。</param>
    /// <param name="add">請求先の金額を足す処理。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task AddReceiptsAsync(
        DateOnly start, DateOnly end, Action<int, Func<ReceivableAmounts, ReceivableAmounts>> add, CancellationToken ct)
    {
        var totals = await (
            from receipt in db.Receipts
            where receipt.ReceiptDate >= start && receipt.ReceiptDate <= end
            from line in receipt.Lines
            group line by new { receipt.CustomerId, line.Behavior } into g
            select new { g.Key.CustomerId, g.Key.Behavior, Amount = g.Sum(l => l.Amount) }).ToListAsync(ct);

        foreach (var t in totals)
        {
            add(t.CustomerId, a => t.Behavior switch
            {
                LineBehavior.Cash or LineBehavior.Check or LineBehavior.BankTransfer => a with { CashReceipts = a.CashReceipts + t.Amount },
                LineBehavior.PromissoryNote or LineBehavior.ElectronicRecord => a with { NoteReceipts = a.NoteReceipts + t.Amount },
                LineBehavior.Offset => a with { OffsetReceipts = a.OffsetReceipts + t.Amount },
                LineBehavior.BankFee => a with { FeeReceipts = a.FeeReceipts + t.Amount },
                LineBehavior.ReceiptDiscount or LineBehavior.CashDiscount => a with { DiscountReceipts = a.DiscountReceipts + t.Amount },
                _ => a with { OtherReceipts = a.OtherReceipts + t.Amount },
            });
        }
    }

    /// <summary>
    /// 月末までに計上した売上のうち、月末までの締日の請求書に載せていない金額（税込）を集計する。
    /// 開始残高の移行前の売上は、最初の請求書に載せるまで未請求。
    /// </summary>
    /// <param name="end">月末。</param>
    /// <param name="add">請求先の金額を足す処理。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task AddUnbilledAsync(
        DateOnly end, Action<int, Func<ReceivableAmounts, ReceivableAmounts>> add, CancellationToken ct)
    {
        var billed = db.Invoices.Where(i => i.Status == InvoiceStatus.Issued && i.ClosingDate <= end);
        var slips = await db.SalesSlips
            .Where(s => s.JournalEntryId != null && s.SalesDate <= end && s.Status != SalesSlipStatus.Cancelled
                && !billed.Any(i => i.Id == s.InvoiceId))
            .GroupBy(s => s.BillingCustomerId)
            .Select(g => new { CustomerId = g.Key, Amount = g.Sum(s => s.AmountExcludingTax + s.TaxAmount) })
            .ToListAsync(ct);
        foreach (var s in slips)
        {
            add(s.CustomerId, a => a with { Unbilled = a.Unbilled + s.Amount });
        }

        var openings = await db.OpeningBalances.AsNoTracking()
            .Where(o => o.Status == OpeningBalanceStatus.Active && o.CutoverDate <= end
                && !billed.Any(i => i.CustomerId == o.CustomerId))
            .ToListAsync(ct);
        foreach (var opening in openings)
        {
            if (opening.Migration is { } migration)
            {
                add(opening.CustomerId, a => a with { Unbilled = a.Unbilled + migration.Sales });
            }
        }
    }

    /// <summary>勘定科目コードから Id を返す。</summary>
    /// <param name="code">勘定科目コード。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>Id。</returns>
    private Task<int> AccountIdAsync(string code, CancellationToken ct)
        => db.Accounts.Where(a => a.Code == code).Select(a => a.Id).SingleAsync(ct);
}
