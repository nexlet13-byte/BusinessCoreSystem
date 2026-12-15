using System.Globalization;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Reports;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Billing;

/// <summary>得意先元帳の条件。</summary>
/// <param name="From">期間の開始日。</param>
/// <param name="To">期間の終了日。</param>
/// <param name="ByBillingCustomer">請求先ごとか。false は得意先ごと（売上明細だけ）。</param>
/// <param name="StaffCode">営業担当者の社員コード（指定なしは全員）。</param>
/// <param name="CustomerCodeFrom">得意先コードの開始。</param>
/// <param name="CustomerCodeTo">得意先コードの終了。</param>
public sealed record CustomerLedgerQuery(
    DateOnly From, DateOnly To, bool ByBillingCustomer = true,
    string? StaffCode = null, string? CustomerCodeFrom = null, string? CustomerCodeTo = null);

/// <summary>
/// 得意先元帳を作る。請求先ごとの元帳の残高は仕訳の売掛金と同じになり、得意先ごとの元帳は売上の明細だけを並べる。
/// </summary>
/// <param name="db">データベース。</param>
/// <param name="renderer">PDF を作る処理。</param>
public sealed class CustomerLedgerService(IAppDbContext db, ICustomerLedgerRenderer renderer)
{
    /// <summary>元帳を作る。</summary>
    /// <param name="query">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>元帳。</returns>
    public async Task<CustomerLedgerModel> BuildAsync(CustomerLedgerQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.From > query.To)
        {
            throw new DomainException("期間の開始は、終了以前の日付にしてください。");
        }

        var targets = await ReportTargets.LoadAsync(db, query.StaffCode, query.CustomerCodeFrom, query.CustomerCodeTo, ct, "得意先");
        var rows = new Dictionary<int, List<CustomerLedgerRow>>();
        void Add(int customerId, CustomerLedgerRow row)
        {
            if (!rows.TryGetValue(customerId, out var list))
            {
                rows[customerId] = list = [];
            }

            list.Add(row);
        }

        await AddSalesAsync(query, Add, ct);
        var carried = new Dictionary<int, decimal>();
        if (query.ByBillingCustomer)
        {
            carried = await CarriedAsync(query.From, ct);
            await AddReceiptsAsync(query, Add, ct);
            await AddOpeningsAsync(query, Add, ct);
            await AddClosingsAsync(query, Add, ct);
        }

        var ids = rows.Keys.Union(carried.Where(c => c.Value != 0).Select(c => c.Key)).ToList();
        var customers = await db.Customers.AsNoTracking().Where(c => ids.Contains(c.Id)).ToListAsync(ct);
        var sheets = customers
            .Where(targets.Matches)
            .OrderBy(c => c.Code, StringComparer.Ordinal)
            .Select(c => Sheet(query, c, targets.StaffOf(c), carried.GetValueOrDefault(c.Id), rows.GetValueOrDefault(c.Id) ?? []))
            .ToList();
        return new CustomerLedgerModel(query.From, query.To, targets.Description, query.ByBillingCustomer, sheets);
    }

    /// <summary>元帳を CSV にする。表計算ソフトで加工できるように、合計の行は入れない。</summary>
    /// <param name="query">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>CSV の中身。</returns>
    public async Task<byte[]> CreateCsvAsync(CustomerLedgerQuery query, CancellationToken ct = default)
    {
        var model = await BuildAsync(query, ct);
        string[] header =
        [
            "得意先コード", "得意先名", "担当者コード", "担当者名", "日付", "伝票番号", "摘要", "数量", "単位", "単価", "売上", "入金", "残高",
        ];
        var lines = model.Sheets.SelectMany(s => s.Rows.Select(r => new[]
        {
            Csv.Text(s.CustomerCode), Csv.Text(s.CustomerName), Csv.Text(s.StaffCode ?? ""), Csv.Text(s.StaffName ?? ""),
            r.Date.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture), Csv.Text(r.Number), Csv.Text(r.Description),
            Number(r.Quantity), Csv.Text(r.Unit), Number(r.UnitPrice), Number(r.Sales), Number(r.Receipt), Number(r.Balance),
        }));
        return Csv.Write(new[] { header }.Concat(lines));
    }

    /// <summary>元帳を PDF にする。</summary>
    /// <param name="query">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>PDF の中身。</returns>
    public async Task<byte[]> CreatePdfAsync(CustomerLedgerQuery query, CancellationToken ct = default)
        => renderer.Render(await BuildAsync(query, ct));

    /// <summary>CSV に書く数値（区切り記号を付けない）。</summary>
    /// <param name="value">値。</param>
    /// <returns>数値の文字列。値がなければ空。</returns>
    private static string Number(decimal? value) => value?.ToString("0.#####", CultureInfo.InvariantCulture) ?? "";

    /// <summary>行を日付の順に並べ、残高を付けて、1社分の元帳にする。</summary>
    /// <param name="query">条件。</param>
    /// <param name="customer">得意先。</param>
    /// <param name="staff">営業担当者。</param>
    /// <param name="carried">前期繰越。</param>
    /// <param name="rows">期間内の行。</param>
    /// <returns>元帳。</returns>
    private static CustomerLedgerSheet Sheet(
        CustomerLedgerQuery query, Customer customer, Employee? staff, decimal carried, List<CustomerLedgerRow> rows)
    {
        // 同じ伝票の中の順序（明細の行の順、消費税は最後）は、追加した順のままにする（OrderBy は安定ソート）。
        var ordered = rows.OrderBy(r => r.Date).ThenBy(r => r.Kind).ThenBy(r => r.Number, StringComparer.Ordinal).ToList();
        if (!query.ByBillingCustomer)
        {
            return new CustomerLedgerSheet(customer.Code, customer.Name, staff?.Code, staff?.Name, ordered, null);
        }

        var balance = carried;
        var result = new List<CustomerLedgerRow>
        {
            new(CustomerLedgerRowKind.Carried, query.From, "", "前期繰越") { Balance = carried },
        };
        foreach (var row in ordered)
        {
            if (row.Kind == CustomerLedgerRowKind.Closing)
            {
                result.Add(row);
                continue;
            }

            // 開始残高の行は、売上の欄にも入金の欄にも出さず、残高だけを増やす。
            balance += row.Kind == CustomerLedgerRowKind.Opening ? row.Balance ?? 0 : (row.Sales ?? 0) - (row.Receipt ?? 0);
            result.Add(row with { Balance = balance });
        }

        return new CustomerLedgerSheet(customer.Code, customer.Name, staff?.Code, staff?.Name, result, balance);
    }

    /// <summary>請求先ごとの、期間の開始日より前の売掛金を返す。</summary>
    /// <param name="from">期間の開始日。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>得意先の Id と残高。</returns>
    private async Task<Dictionary<int, decimal>> CarriedAsync(DateOnly from, CancellationToken ct)
    {
        var totals = await (
            from entry in db.JournalEntries
            where entry.EntryDate < @from
            from line in entry.Lines
            join account in db.Accounts on line.AccountId equals account.Id
            where account.Code == SystemAccountCodes.AccountsReceivable && line.CustomerId != null
            group line by line.CustomerId into g
            select new { CustomerId = g.Key!.Value, Balance = g.Sum(l => l.Debit - l.Credit) }).ToListAsync(ct);
        return totals.ToDictionary(t => t.CustomerId, t => t.Balance);
    }

    /// <summary>期間内に計上した伝票の、明細と消費税の行を足す。赤伝と、赤伝で打ち消した伝票も出す。</summary>
    /// <param name="query">条件。</param>
    /// <param name="add">行を足す処理。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task AddSalesAsync(CustomerLedgerQuery query, Action<int, CustomerLedgerRow> add, CancellationToken ct)
    {
        var slips = await db.SalesSlips.AsNoTracking().Include(s => s.Lines)
            .Where(s => s.SalesDate >= query.From && s.SalesDate <= query.To
                && (s.Status == SalesSlipStatus.Posted || s.Status == SalesSlipStatus.Reversed))
            .ToListAsync(ct);
        var customerIds = slips.Select(s => s.CustomerId).Distinct().ToList();
        var names = await db.Customers.AsNoTracking().Where(c => customerIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.Name, ct);

        foreach (var slip in slips)
        {
            var owner = query.ByBillingCustomer ? slip.BillingCustomerId : slip.CustomerId;
            var date = slip.SalesDate!.Value;

            // 請求先ごとの元帳で、請求先と違う得意先の伝票は、最初の行に得意先名を出す。
            var other = query.ByBillingCustomer && slip.CustomerId != slip.BillingCustomerId
                ? $"（得意先：{names[slip.CustomerId]}）"
                : "";
            foreach (var line in slip.Lines.OrderBy(l => l.LineNo))
            {
                var printed = ReportLines.From(line, "");
                var category = line.Behavior == LineBehavior.Normal ? "" : $"[{line.CategoryName}] ";
                var reduced = line.TaxCategory == TaxCategory.Reduced ? " ※" : "";
                add(owner, new CustomerLedgerRow(CustomerLedgerRowKind.Sales, date, slip.SlipNumber, $"{category}{printed.ProductName}{reduced}{other}")
                {
                    Quantity = printed.IsAdjustment ? null : line.Quantity,
                    Unit = printed.IsAdjustment ? "" : line.Unit,
                    UnitPrice = printed.IsAdjustment ? null : line.UnitPrice,
                    Sales = line.Amount,
                });
                other = "";
            }

            if (slip.TaxAmount != 0)
            {
                add(owner, new CustomerLedgerRow(CustomerLedgerRowKind.Sales, date, slip.SlipNumber, "消費税")
                {
                    Sales = slip.TaxAmount,
                    IsTax = true,
                });
            }
        }
    }

    /// <summary>期間内の入金の明細の行を足す。</summary>
    /// <param name="query">条件。</param>
    /// <param name="add">行を足す処理。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task AddReceiptsAsync(CustomerLedgerQuery query, Action<int, CustomerLedgerRow> add, CancellationToken ct)
    {
        var receipts = await db.Receipts.AsNoTracking().Include(r => r.Lines)
            .Where(r => r.ReceiptDate >= query.From && r.ReceiptDate <= query.To)
            .ToListAsync(ct);
        foreach (var receipt in receipts)
        {
            var cancel = receipt.ReversalOfId is null ? "" : "の取消";
            foreach (var line in receipt.Lines.OrderBy(l => l.LineNo))
            {
                add(receipt.CustomerId, new CustomerLedgerRow(
                    CustomerLedgerRowKind.Receipt, receipt.ReceiptDate, receipt.ReceiptNumber, $"入金：{line.CategoryName}{cancel}")
                {
                    Receipt = line.Amount,
                });
            }
        }
    }

    /// <summary>期間内の開始残高の行を足す。取り消した開始残高は、仕訳が打ち消し合うので出さない。</summary>
    /// <param name="query">条件。</param>
    /// <param name="add">行を足す処理。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task AddOpeningsAsync(CustomerLedgerQuery query, Action<int, CustomerLedgerRow> add, CancellationToken ct)
    {
        var openings = await db.OpeningBalances.AsNoTracking()
            .Where(o => o.Status == OpeningBalanceStatus.Active && o.CutoverDate >= query.From && o.CutoverDate <= query.To
                && o.MonthEndBalance != 0)
            .ToListAsync(ct);
        foreach (var opening in openings)
        {
            // Balance には、残高に足す金額を入れておく（並べた後に累計へ置き換える）。
            add(opening.CustomerId, new CustomerLedgerRow(CustomerLedgerRowKind.Opening, opening.CutoverDate, "", "開始残高")
            {
                Balance = opening.MonthEndBalance,
            });
        }
    }

    /// <summary>期間内の締めの行と、締めで生じた消費税の調整の行を足す。取り消した請求書は出さない。</summary>
    /// <param name="query">条件。</param>
    /// <param name="add">行を足す処理。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task AddClosingsAsync(CustomerLedgerQuery query, Action<int, CustomerLedgerRow> add, CancellationToken ct)
    {
        var invoices = await db.Invoices.AsNoTracking()
            .Where(i => i.Status == InvoiceStatus.Issued && i.ClosingDate >= query.From && i.ClosingDate <= query.To)
            .ToListAsync(ct);
        foreach (var invoice in invoices)
        {
            if (invoice.TaxAdjustment != 0)
            {
                add(invoice.CustomerId, new CustomerLedgerRow(
                    CustomerLedgerRowKind.TaxAdjustment, invoice.ClosingDate, invoice.InvoiceNumber, "消費税の調整（締め）")
                {
                    Sales = invoice.TaxAdjustment,
                    IsTax = true,
                });
            }

            var billed = invoice.BilledAmount.ToString("N0", CultureInfo.InvariantCulture);
            add(invoice.CustomerId, new CustomerLedgerRow(
                CustomerLedgerRowKind.Closing, invoice.ClosingDate, invoice.InvoiceNumber, $"── 締め　請求額 {billed} 円 ──"));
        }
    }
}
