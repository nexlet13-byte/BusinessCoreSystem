using System.Globalization;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Reports;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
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
    /// <summary>一覧表の内容を作る。</summary>
    /// <param name="query">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧表。</returns>
    public async Task<ReceivableBalanceModel> BuildAsync(ReceivableBalanceQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var start = new DateOnly(query.Month.Year, query.Month.Month, 1);
        var end = new DateOnly(start.Year, start.Month, DateTime.DaysInMonth(start.Year, start.Month));
        var targets = await ReportTargets.LoadAsync(db, query.StaffCode, query.CustomerCodeFrom, query.CustomerCodeTo, ct);

        var amounts = new Dictionary<int, ReceivableAmounts>();
        void Add(int customerId, Func<ReceivableAmounts, ReceivableAmounts> change)
            => amounts[customerId] = change(amounts.GetValueOrDefault(customerId) ?? new ReceivableAmounts());

        await AddJournalsAsync(start, end, Add, ct);
        await AddReceiptsAsync(start, end, Add, ct);
        await AddUnbilledAsync(end, Add, ct);

        // 条件に合う請求先を読み、金額のあるものだけを残す（Id の一覧を IN 句で渡さない）。
        var customers = await ReportTargets.Slim(targets.Filter(db.Customers)).ToListAsync(ct);
        var rows = customers
            .Where(c => amounts.TryGetValue(c.Id, out var a) && !a.IsEmpty)
            .OrderBy(c => c.Code, StringComparer.Ordinal)
            .Select(c =>
            {
                var staff = targets.StaffOf(c);
                return new ReceivableBalanceRow(c.Code, c.Name, staff?.Code, staff?.Name, amounts[c.Id]);
            })
            .ToList();
        var groups = ReportTargets.Group(rows, r => (r.StaffCode, r.StaffName), query.Subtotals)
            .Select(g => new ReceivableBalanceGroup(g.Label, g.Rows))
            .ToList();
        return new ReceivableBalanceModel(start, targets.Description, groups);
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
            "入金計", "当月末残高", "未請求の売上",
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
                .Concat(values.Select(v => Csv.Amount(v)));
        });
        return Csv.Write(new[] { header.AsEnumerable() }.Concat(lines));
    }

    /// <summary>一覧表を PDF にする。</summary>
    /// <param name="query">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>PDF の中身。</returns>
    public async Task<byte[]> CreatePdfAsync(ReceivableBalanceQuery query, CancellationToken ct = default)
        => renderer.Render(await BuildAsync(query, ct));

    /// <summary>
    /// 売掛金の前月末残高（月次残高と仕訳）と、当月の仕訳から売上・消費税を集計する。
    /// 開始残高の仕訳は売上ではないので前月末残高に入れる。入金の仕訳は、入金の明細から別に集計する。
    /// 仕訳の種別で分類する。新しい種別の仕訳は、ここに分類を足さないと例外になる（残高から黙って消えて、試算表とずれるのを防ぐ）。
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

        // 前月末残高は、得意先の元帳の前期繰越と同じ問い合わせで求める（食い違わないように）。
        var previous = await ReceivableLedger.Before(db, start)
            .GroupBy(l => l.CustomerId)
            .Select(g => new { CustomerId = g.Key, Balance = g.Sum(l => l.Amount) }).ToListAsync(ct);
        foreach (var p in previous)
        {
            add(p.CustomerId, a => a with { Previous = a.Previous + p.Balance });
        }

        var lines = await (
            from entry in db.JournalEntries
            where entry.EntryDate >= start && entry.EntryDate <= end
                && (entry.Lines.Any(l => l.AccountId == receivableId) || entry.SourceType == JournalSourceType.ClosingAdjustment)
            from line in entry.Lines
            where line.AccountId == receivableId || line.AccountId == taxId
            select new { EntryId = entry.Id, entry.SourceType, line.AccountId, line.CustomerId, line.Debit, line.Credit }).ToListAsync(ct);

        // 締めの調整仕訳は、内税の消費税の差だけのとき売掛金の行がない（請求額は動かない）。請求書から得意先を求める。
        var closingEntryIds = lines.Where(l => l.SourceType == JournalSourceType.ClosingAdjustment).Select(l => l.EntryId).Distinct().ToList();
        var closingCustomers = closingEntryIds.Count == 0
            ? []
            : await db.Invoices.AsNoTracking()
                .Where(i => (i.JournalEntry != null && i.JournalEntry.EntryDate >= start && i.JournalEntry.EntryDate <= end)
                    || (i.CancelJournalEntry != null && i.CancelJournalEntry.EntryDate >= start && i.CancelJournalEntry.EntryDate <= end))
                .Select(i => new { i.CustomerId, i.JournalEntryId, i.CancelJournalEntryId })
                .ToListAsync(ct);

        // 仕訳の種別で分類する（入金は入金の明細から別に集計するので、ここでは数えない）。
        foreach (var entry in lines.GroupBy(l => l.EntryId))
        {
            var sourceType = entry.First().SourceType;
            var tax = entry.Where(l => l.AccountId == taxId).Sum(l => l.Credit - l.Debit);
            var receivables = entry.Where(l => l.AccountId == receivableId && l.CustomerId != null)
                .Select(l => (CustomerId: l.CustomerId!.Value, Amount: l.Debit - l.Credit)).ToList();
            if (receivables.Count == 0 && sourceType == JournalSourceType.ClosingAdjustment)
            {
                var owner = closingCustomers.FirstOrDefault(i => i.JournalEntryId == entry.Key || i.CancelJournalEntryId == entry.Key)
                    ?? throw new InvalidOperationException($"締めの調整仕訳 {entry.Key} の請求書がありません。");
                receivables.Add((owner.CustomerId, 0m));
            }

            foreach (var (customerId, amount) in receivables)
            {
                switch (sourceType)
                {
                    case JournalSourceType.Receipt:
                    case JournalSourceType.AllowanceOpeningBalance:
                    case JournalSourceType.AllowanceProvision:
                        break;
                    case JournalSourceType.OpeningBalance:
                        add(customerId, a => a with { Previous = a.Previous + amount });
                        break;
                    case JournalSourceType.Sales:
                    case JournalSourceType.ClosingAdjustment:
                        add(customerId, a => a with { Sales = a.Sales + amount - tax, Tax = a.Tax + tax });
                        break;
                    default:
                        throw new InvalidOperationException($"仕訳の種別 {sourceType} の分類がありません（仕訳 {entry.Key}）。");
                }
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
            .Where(s => s.JournalEntryId != null && s.SalesDate <= end && s.Status != SalesSlipStatus.Cancelled && !s.IsCashSale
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
