using System.Globalization;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Reports;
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
    /// <summary>元帳を作る（対象の全社）。PDF と CSV に使う。</summary>
    /// <param name="query">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>元帳。</returns>
    public async Task<CustomerLedgerModel> BuildAsync(CustomerLedgerQuery query, CancellationToken ct = default)
    {
        var targets = await LoadTargetsAsync(query, ct);
        var (rows, carried) = await LoadRowsAsync(query, targets.Scope(db.Customers), ct);
        var ids = rows.Keys.Union(carried.Where(c => c.Value != 0).Select(c => c.Key)).ToHashSet();
        var customers = await ReportTargets.Slim(targets.Filter(db.Customers)).ToListAsync(ct);
        var sheets = customers
            .Where(c => ids.Contains(c.Id))
            .OrderBy(c => c.Code, StringComparer.Ordinal)
            .Select(c => Sheet(query, c, targets.StaffOf(c), carried.GetValueOrDefault(c.Id), rows.GetValueOrDefault(c.Id) ?? []))
            .ToList();
        return new CustomerLedgerModel(query.From, query.To, targets.Description, query.ByBillingCustomer, sheets);
    }

    /// <summary>
    /// 画面に出す元帳を作る。対象の会社の一覧（切り替えの選択欄）は全社分を出し、明細は表示する1社の分だけを読む。
    /// </summary>
    /// <param name="query">条件。</param>
    /// <param name="showCode">表示する会社のコード。指定がないか、対象にないコードなら先頭の会社。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面の元帳。</returns>
    public async Task<CustomerLedgerScreen> BuildScreenAsync(CustomerLedgerQuery query, string? showCode, CancellationToken ct = default)
    {
        var targets = await LoadTargetsAsync(query, ct);
        var scope = targets.Scope(db.Customers);

        // 行のある会社（と、前期繰越のある会社）を、明細を読まずに求める。
        var owners = await OwnersAsync(query, scope, ct);
        var customers = await ReportTargets.Slim(targets.Filter(db.Customers)).ToListAsync(ct);
        var choices = customers.Where(c => owners.Contains(c.Id)).OrderBy(c => c.Code, StringComparer.Ordinal).ToList();
        var shown = choices.FirstOrDefault(c => c.Code == showCode) ?? choices.FirstOrDefault();

        CustomerLedgerSheet? sheet = null;
        if (shown is not null)
        {
            var (rows, carried) = await LoadRowsAsync(query, db.Customers.Where(c => c.Id == shown.Id), ct);
            sheet = Sheet(query, shown, targets.StaffOf(shown), carried.GetValueOrDefault(shown.Id), rows.GetValueOrDefault(shown.Id) ?? []);
        }

        return new CustomerLedgerScreen(
            query.From, query.To, query.ByBillingCustomer, choices.Select(c => new CustomerLedgerChoice(c.Code, c.Name)).ToList(), sheet);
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
            Csv.Date(r.Date), Csv.Text(r.Number), Csv.Text(r.Description),
            Csv.Number(r.Quantity), Csv.Text(r.Unit), Csv.Number(r.UnitPrice), Csv.Number(r.Sales), Csv.Number(r.Receipt), Csv.Number(r.Balance),
        }));
        return Csv.Write(new[] { header }.Concat(lines));
    }

    /// <summary>元帳を PDF にする。</summary>
    /// <param name="query">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>PDF の中身。</returns>
    public async Task<byte[]> CreatePdfAsync(CustomerLedgerQuery query, CancellationToken ct = default)
        => renderer.Render(await BuildAsync(query, ct));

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

    /// <summary>条件を確かめて、対象の絞り込みを読み込む。</summary>
    /// <param name="query">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>対象の絞り込み。</returns>
    private async Task<ReportTargets> LoadTargetsAsync(CustomerLedgerQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.From > query.To)
        {
            throw new DomainException("期間の開始は、終了以前の日付にしてください。");
        }

        return await ReportTargets.LoadAsync(db, query.StaffCode, query.CustomerCodeFrom, query.CustomerCodeTo, ct, "得意先");
    }

    /// <summary>対象の会社（得意先の Id）ごとの、期間内の行と前期繰越を読む。</summary>
    /// <param name="query">条件。</param>
    /// <param name="scope">読む会社の問い合わせ（問い合わせの中の EXISTS に使う）。null なら絞り込まない。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>会社ごとの行と、前期繰越（得意先ごとの場合は空）。</returns>
    private async Task<(Dictionary<int, List<CustomerLedgerRow>> Rows, Dictionary<int, decimal> Carried)> LoadRowsAsync(
        CustomerLedgerQuery query, IQueryable<Customer>? scope, CancellationToken ct)
    {
        var rows = new Dictionary<int, List<CustomerLedgerRow>>();
        void Add(int customerId, CustomerLedgerRow row)
        {
            if (!rows.TryGetValue(customerId, out var list))
            {
                rows[customerId] = list = [];
            }

            list.Add(row);
        }

        await AddSalesAsync(query, scope, Add, ct);
        var carried = new Dictionary<int, decimal>();
        if (query.ByBillingCustomer)
        {
            carried = await CarriedAsync(query.From, scope, ct);
            await AddReceiptsAsync(query, scope, Add, ct);
            await AddOpeningsAsync(query, scope, Add, ct);
            await AddClosingsAsync(query, scope, Add, ct);
        }

        return (rows, carried);
    }

    /// <summary>期間内の行（売上・入金・開始残高・締め）か、前期繰越のある会社の Id を、明細を読まずに求める。</summary>
    /// <param name="query">条件。</param>
    /// <param name="scope">対象の会社の問い合わせ（問い合わせの中の EXISTS に使う）。null なら絞り込まない。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>会社の Id。</returns>
    private async Task<HashSet<int>> OwnersAsync(CustomerLedgerQuery query, IQueryable<Customer>? scope, CancellationToken ct)
    {
        var slips = SlipsQuery(query, scope);
        var owners = (query.ByBillingCustomer
            ? await slips.Select(s => s.BillingCustomerId).Distinct().ToListAsync(ct)
            : await slips.Select(s => s.CustomerId).Distinct().ToListAsync(ct)).ToHashSet();
        if (!query.ByBillingCustomer)
        {
            return owners;
        }

        owners.UnionWith((await CarriedAsync(query.From, scope, ct)).Where(c => c.Value != 0).Select(c => c.Key));
        owners.UnionWith(await ReceiptsQuery(query, scope).Select(r => r.CustomerId).Distinct().ToListAsync(ct));
        owners.UnionWith(await OpeningsQuery(query, scope).Select(o => o.CustomerId).Distinct().ToListAsync(ct));
        owners.UnionWith(await InvoicesQuery(query, scope).Select(i => i.CustomerId).Distinct().ToListAsync(ct));
        return owners;
    }

    /// <summary>期間内に計上した伝票（赤伝と、赤伝で打ち消した伝票を含む）。</summary>
    /// <param name="query">条件。</param>
    /// <param name="scope">対象の会社の問い合わせ（問い合わせの中の EXISTS に使う）。null なら絞り込まない。</param>
    /// <returns>伝票の検索。</returns>
    private IQueryable<SalesSlip> SlipsQuery(CustomerLedgerQuery query, IQueryable<Customer>? scope)
    {
        var slips = db.SalesSlips.AsNoTracking()
            .Where(s => s.SalesDate >= query.From && s.SalesDate <= query.To
                && (s.Status == SalesSlipStatus.Posted || s.Status == SalesSlipStatus.Reversed));
        if (scope is null)
        {
            return slips;
        }

        return query.ByBillingCustomer ? slips.Where(s => scope.Any(c => c.Id == s.BillingCustomerId)) : slips.Where(s => scope.Any(c => c.Id == s.CustomerId));
    }

    /// <summary>期間内の入金。</summary>
    /// <param name="query">条件。</param>
    /// <param name="scope">対象の会社の問い合わせ（問い合わせの中の EXISTS に使う）。null なら絞り込まない。</param>
    /// <returns>入金の検索。</returns>
    private IQueryable<Receipt> ReceiptsQuery(CustomerLedgerQuery query, IQueryable<Customer>? scope)
    {
        var receipts = db.Receipts.AsNoTracking().Where(r => r.ReceiptDate >= query.From && r.ReceiptDate <= query.To);
        return scope is null ? receipts : receipts.Where(r => scope.Any(c => c.Id == r.CustomerId));
    }

    /// <summary>期間内の開始残高（取り消していないもの）。</summary>
    /// <param name="query">条件。</param>
    /// <param name="scope">対象の会社の問い合わせ（問い合わせの中の EXISTS に使う）。null なら絞り込まない。</param>
    /// <returns>開始残高の検索。</returns>
    private IQueryable<OpeningBalance> OpeningsQuery(CustomerLedgerQuery query, IQueryable<Customer>? scope)
    {
        var openings = db.OpeningBalances.AsNoTracking()
            .Where(o => o.Status == OpeningBalanceStatus.Active && o.CutoverDate >= query.From && o.CutoverDate <= query.To
                && o.MonthEndBalance != 0);
        return scope is null ? openings : openings.Where(o => scope.Any(c => c.Id == o.CustomerId));
    }

    /// <summary>期間内の締日の請求書（取り消していないもの）。</summary>
    /// <param name="query">条件。</param>
    /// <param name="scope">対象の会社の問い合わせ（問い合わせの中の EXISTS に使う）。null なら絞り込まない。</param>
    /// <returns>請求書の検索。</returns>
    private IQueryable<Invoice> InvoicesQuery(CustomerLedgerQuery query, IQueryable<Customer>? scope)
    {
        var invoices = db.Invoices.AsNoTracking()
            .Where(i => i.Status == InvoiceStatus.Issued && i.ClosingDate >= query.From && i.ClosingDate <= query.To);
        return scope is null ? invoices : invoices.Where(i => scope.Any(c => c.Id == i.CustomerId));
    }

    /// <summary>請求先ごとの、期間の開始日より前の売掛金を返す。</summary>
    /// <param name="from">期間の開始日。</param>
    /// <param name="scope">対象の会社の問い合わせ（問い合わせの中の EXISTS に使う）。null なら絞り込まない。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>得意先の Id と残高。</returns>
    private async Task<Dictionary<int, decimal>> CarriedAsync(DateOnly from, IQueryable<Customer>? scope, CancellationToken ct)
    {
        var lines = ReceivableLedger.Before(db, @from);
        if (scope is not null)
        {
            lines = lines.Where(l => scope.Any(c => c.Id == l.CustomerId));
        }

        var totals = await lines
            .GroupBy(l => l.CustomerId)
            .Select(g => new { CustomerId = g.Key, Balance = g.Sum(l => l.Amount) })
            .ToListAsync(ct);
        return totals.ToDictionary(t => t.CustomerId, t => t.Balance);
    }

    /// <summary>期間内に計上した伝票の、明細と消費税の行を足す。赤伝と、赤伝で打ち消した伝票も出す。</summary>
    /// <param name="query">条件。</param>
    /// <param name="scope">対象の会社の問い合わせ（問い合わせの中の EXISTS に使う）。null なら絞り込まない。</param>
    /// <param name="add">行を足す処理。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task AddSalesAsync(CustomerLedgerQuery query, IQueryable<Customer>? scope, Action<int, CustomerLedgerRow> add, CancellationToken ct)
    {
        var slips = await SlipsQuery(query, scope).Include(s => s.Lines).ToListAsync(ct);

        // 得意先名が要るのは、請求先ごとの元帳で、請求先と違う得意先の伝票があるときだけ。名称の列だけを全件読む（Id の一覧を IN 句で渡さない）。
        var names = query.ByBillingCustomer && slips.Any(s => s.CustomerId != s.BillingCustomerId)
            ? (await db.Customers.AsNoTracking().Select(c => new { c.Id, c.Name }).ToListAsync(ct)).ToDictionary(c => c.Id, c => c.Name)
            : [];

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
                // 単価が税込の行は、単価・数量と金額（税抜）が合わないので、印を付ける。
                var inclusive = line.IsTaxInclusive ? " 内" : "";
                add(owner, new CustomerLedgerRow(CustomerLedgerRowKind.Sales, date, slip.SlipNumber, $"{category}{printed.ProductName}{reduced}{inclusive}{other}")
                {
                    Quantity = printed.IsAdjustment ? null : line.Quantity,
                    Unit = printed.IsAdjustment ? "" : line.Unit,
                    UnitPrice = printed.IsAdjustment ? null : line.UnitPrice,
                    Sales = line.NetAmount,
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
    /// <param name="scope">対象の会社の問い合わせ（問い合わせの中の EXISTS に使う）。null なら絞り込まない。</param>
    /// <param name="add">行を足す処理。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task AddReceiptsAsync(CustomerLedgerQuery query, IQueryable<Customer>? scope, Action<int, CustomerLedgerRow> add, CancellationToken ct)
    {
        var receipts = await ReceiptsQuery(query, scope).Include(r => r.Lines).ToListAsync(ct);
        foreach (var receipt in receipts)
        {
            var cancel = receipt.ReversalOfId is null ? "" : "の取消";
            // 取消でないマイナスの入金は、現金売りの返品で自動登録した払戻し。
            var kind = receipt.ReversalOfId is null && receipt.Total < 0 ? "払戻し" : "入金";
            foreach (var line in receipt.Lines.OrderBy(l => l.LineNo))
            {
                add(receipt.CustomerId, new CustomerLedgerRow(
                    CustomerLedgerRowKind.Receipt, receipt.ReceiptDate, receipt.ReceiptNumber, $"{kind}：{line.CategoryName}{cancel}")
                {
                    Receipt = line.Amount,
                });
            }
        }
    }

    /// <summary>期間内の開始残高の行を足す。取り消した開始残高は、仕訳が打ち消し合うので出さない。</summary>
    /// <param name="query">条件。</param>
    /// <param name="scope">対象の会社の問い合わせ（問い合わせの中の EXISTS に使う）。null なら絞り込まない。</param>
    /// <param name="add">行を足す処理。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task AddOpeningsAsync(CustomerLedgerQuery query, IQueryable<Customer>? scope, Action<int, CustomerLedgerRow> add, CancellationToken ct)
    {
        var openings = await OpeningsQuery(query, scope).ToListAsync(ct);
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
    /// <param name="scope">対象の会社の問い合わせ（問い合わせの中の EXISTS に使う）。null なら絞り込まない。</param>
    /// <param name="add">行を足す処理。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task AddClosingsAsync(CustomerLedgerQuery query, IQueryable<Customer>? scope, Action<int, CustomerLedgerRow> add, CancellationToken ct)
    {
        var invoices = await InvoicesQuery(query, scope).ToListAsync(ct);
        foreach (var invoice in invoices)
        {
            // 調整仕訳と同じに、内税の明細に含まれる消費税の差（ΔTi）は売上から引き、消費税の差（ΔT）は消費税に足す。
            // 2行の合計が、請求額（売掛金）の動き。
            if (invoice.IncludedTaxAdjustment != 0)
            {
                add(invoice.CustomerId, new CustomerLedgerRow(
                    CustomerLedgerRowKind.TaxAdjustment, invoice.ClosingDate, invoice.InvoiceNumber, "売上の調整（締め・内税分）")
                {
                    Sales = -invoice.IncludedTaxAdjustment,
                });
            }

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
