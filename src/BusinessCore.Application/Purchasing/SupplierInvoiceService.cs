using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Accounting;
using BusinessCore.Application.Common;
using BusinessCore.Application.Lookup;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Purchasing;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Purchasing;

/// <summary>
/// 仕入先の請求書の登録・取消・照会（仕入の確定）。入荷（暫定の額で在庫と買掛金に計上済み）と突き合わせ、
/// 請求額との差（単価の差＝仕入価格差異、消費税の差）を仕訳にして、買掛金を請求額にそろえる。在庫の評価額は直さない。
/// 確定と同じトランザクションで、商品の原価単価を、更新方法に従って更新する。
/// </summary>
/// <param name="db">データベース。</param>
/// <param name="numbers">伝票番号の採番。</param>
/// <param name="submissions">二重登録の防止。</param>
/// <param name="journals">仕訳の表示。</param>
/// <param name="timeProvider">現在日時。</param>
public sealed class SupplierInvoiceService(
    IAppDbContext db, IDocumentNumberGenerator numbers, SubmissionGuard submissions, JournalService journals, TimeProvider timeProvider)
{
    /// <summary>一覧の1ページの件数。</summary>
    private const int PageSize = 20;

    /// <summary>請求日の下限。</summary>
    private static readonly DateOnly EarliestDate = new(2000, 1, 1);

    /// <summary>請求書の一覧を、新しい順で返す（取り消したものを含む）。</summary>
    /// <param name="search">検索条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧の1ページ分。</returns>
    public async Task<PagedResult<SupplierInvoiceListItem>> SearchAsync(SupplierInvoiceSearch search, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(search);
        var query =
            from i in db.SupplierInvoices.AsNoTracking()
            join s in db.Suppliers.AsNoTracking() on i.SupplierId equals s.Id
            select new { Invoice = i, Supplier = s };

        var number = MasterLookupService.NormalizeCode(search.InvoiceNumber);
        if (number.Length > 0)
        {
            query = query.Where(x => x.Invoice.InvoiceNumber.Contains(number));
        }

        if (!string.IsNullOrWhiteSpace(search.SupplierInvoiceNumber))
        {
            var text = search.SupplierInvoiceNumber.Trim();
            query = query.Where(x => x.Invoice.SupplierInvoiceNumber.Contains(text));
        }

        var supplierCode = MasterLookupService.NormalizeCode(search.SupplierCode);
        if (supplierCode.Length > 0)
        {
            query = query.Where(x => x.Supplier.Code == supplierCode);
        }

        if (search.Status is { } status)
        {
            query = query.Where(x => x.Invoice.Status == status);
        }

        if (search.From is { } from)
        {
            query = query.Where(x => x.Invoice.InvoiceDate >= from);
        }

        if (search.To is { } to)
        {
            query = query.Where(x => x.Invoice.InvoiceDate <= to);
        }

        return await query
            .OrderByDescending(x => x.Invoice.InvoiceDate).ThenByDescending(x => x.Invoice.Id)
            .Select(x => new SupplierInvoiceListItem(
                x.Invoice.Id, x.Invoice.InvoiceNumber, x.Invoice.SupplierInvoiceNumber, x.Invoice.InvoiceDate, x.Invoice.DueDate, x.Supplier.Name,
                x.Invoice.Lines.Sum(l => l.Amount) + x.Invoice.Taxes.Sum(t => t.TaxAmount), x.Invoice.Status))
            .ToPagedResultAsync(search.Page, PageSize, ct);
    }

    /// <summary>一覧を開いたときの検索条件。請求日は1ヵ月前から当日まで。</summary>
    /// <returns>検索条件。</returns>
    public SupplierInvoiceSearch DefaultSearch()
    {
        var today = timeProvider.Today();
        return new SupplierInvoiceSearch(From: today.AddMonths(-1), To: today);
    }

    /// <summary>請求書の詳細を返す。</summary>
    /// <param name="id">請求書の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>詳細。</returns>
    /// <exception cref="NotFoundException">請求書がないとき。</exception>
    public async Task<SupplierInvoiceDetail> GetDetailAsync(int id, CancellationToken ct = default)
    {
        var invoice = await db.SupplierInvoices.AsNoTracking()
            .Include(i => i.Lines).Include(i => i.Taxes)
            .Include(i => i.JournalEntry!).ThenInclude(j => j.Lines)
            .Include(i => i.CancelJournalEntry!).ThenInclude(j => j.Lines)
            .SingleOrDefaultAsync(i => i.Id == id, ct)
            ?? throw NotFoundException.For<SupplierInvoice>(id);
        var supplier = await db.Suppliers.AsNoTracking().SingleAsync(s => s.Id == invoice.SupplierId, ct);
        var productIds = invoice.Lines.Where(l => l.ProductId != null).Select(l => l.ProductId!.Value).ToList();
        var codes = await db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Code, ct);
        var accountIds = invoice.Lines.Where(l => l.AccountId != null).Select(l => l.AccountId!.Value).ToList();
        var accounts = await db.Accounts.AsNoTracking().Where(a => accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Code + " " + a.Name, ct);
        // 突き合わせた入荷。取り消した請求書は、入荷が未仕入に戻っているので、入荷の明細（請求書の明細が指す入荷の明細）から探す。
        var receivingLineIds = invoice.Lines.Where(l => l.ReceivingLineId != null).Select(l => l.ReceivingLineId!.Value).ToList();
        var receivings = await db.Receivings.AsNoTracking()
            .Where(r => r.Lines.Any(l => receivingLineIds.Contains(l.Id)))
            .OrderBy(r => r.ReceivingDate).ThenBy(r => r.Id)
            .Select(r => new { r.Id, r.ReceivingNumber }).ToListAsync(ct);
        var returnLineIds = invoice.Lines.Where(l => l.PurchaseReturnLineId != null).Select(l => l.PurchaseReturnLineId!.Value).ToList();
        var returns = await db.PurchaseReturns.AsNoTracking()
            .Where(r => r.Lines.Any(l => returnLineIds.Contains(l.Id)))
            .OrderBy(r => r.ReturnDate).ThenBy(r => r.Id)
            .Select(r => new { r.Id, r.ReturnNumber }).ToListAsync(ct);

        var entries = new List<JournalEntry>();
        if (invoice.JournalEntry is not null)
        {
            entries.Add(invoice.JournalEntry);
        }

        if (invoice.CancelJournalEntry is not null)
        {
            entries.Add(invoice.CancelJournalEntry);
        }

        var views = await journals.ToViewsAsync(entries, ct);
        return new SupplierInvoiceDetail(
            invoice.Id, invoice.InvoiceNumber, invoice.SupplierInvoiceNumber, invoice.InvoiceDate, invoice.DueDate, supplier.Code, supplier.Name,
            invoice.Note, invoice.Status,
            invoice.Lines.OrderBy(l => l.LineNo).Select(l => new SupplierInvoiceLineDetail(
                l.LineNo, codes.GetValueOrDefault(l.ProductId ?? 0, string.Empty), l.Description,
                l.AccountId is { } accountId ? accounts.GetValueOrDefault(accountId) : null,
                l.Unit, l.Quantity, l.UnitPrice, l.TaxCategory, l.Amount, l.ProvisionalAmount, l.IsLinked)).ToList(),
            invoice.Taxes.OrderBy(t => t.TaxCategory).Select(t => new SupplierInvoiceTaxDetail(
                new TaxRate(t.TaxCategory, t.TaxRate).Label, t.AmountExcludingTax, t.TaxAmount, t.CalculatedTaxAmount, t.IsEntered)).ToList(),
            invoice.AmountExcludingTax, invoice.TaxAmount, invoice.PriceVariance, invoice.TaxVariance,
            receivings.Select(r => (r.Id, r.ReceivingNumber)).ToList(),
            returns.Select(r => (r.Id, r.ReturnNumber)).ToList(),
            invoice.JournalEntry is null ? null : views[0],
            invoice.CancelJournalEntry is null ? null : views[^1],
            invoice.CreatedBy, BusinessCalendar.ToJapanTime(invoice.CreatedAt), Convert.ToBase64String(invoice.RowVersion));
    }

    /// <summary>未仕入の入荷（入荷済みで、仕入を確定していない入荷）を、入荷日の順で返す。</summary>
    /// <param name="supplierId">仕入先の Id（空なら全部）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>未仕入の入荷。</returns>
    public async Task<IReadOnlyList<UnpurchasedReceiving>> UnpurchasedAsync(int? supplierId, CancellationToken ct = default)
    {
        var query = db.Receivings.AsNoTracking().Include(r => r.Lines)
            .Where(r => r.Status == ReceivingStatus.Received && r.SupplierInvoiceId == null);
        if (supplierId is { } id)
        {
            query = query.Where(r => r.SupplierId == id);
        }

        var receivings = await query.OrderBy(r => r.ReceivingDate).ThenBy(r => r.Id).ToListAsync(ct);
        var supplierIds = receivings.Select(r => r.SupplierId).Distinct().ToList();
        var suppliers = await db.Suppliers.AsNoTracking().Where(s => supplierIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        var warehouseIds = receivings.Select(r => r.WarehouseId).Distinct().ToList();
        var warehouses = await db.Warehouses.AsNoTracking().Where(w => warehouseIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Code + " " + w.Name, ct);
        var productIds = receivings.SelectMany(r => r.Lines).Select(l => l.ProductId).Distinct().ToList();
        var codes = await db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Code, ct);

        return receivings.Select(r => new UnpurchasedReceiving(
            r.Id, r.ReceivingNumber, r.ReceivingDate, r.SupplierId, suppliers[r.SupplierId].Code, suppliers[r.SupplierId].Name, warehouses[r.WarehouseId],
            r.AmountExcludingTax, r.CalculateTax().Sum(t => t.TaxAmount),
            r.Lines.Where(l => l.AcceptedQuantity > 0).OrderBy(l => l.LineNo).Select(l => new UnpurchasedLine(
                l.Id, l.LineNo, codes.GetValueOrDefault(l.ProductId, string.Empty), l.ProductName, l.Unit, l.AcceptedQuantity, l.UnitPrice, l.Amount)).ToList()))
            .ToList();
    }

    /// <summary>未仕入の仕入返品（返品済みで、請求書の赤伝で確定していない返品）を、返品日の順で返す。</summary>
    /// <param name="supplierId">仕入先の Id（空なら全部）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>未仕入の仕入返品。</returns>
    public async Task<IReadOnlyList<UnpurchasedReturn>> UnpurchasedReturnsAsync(int? supplierId, CancellationToken ct = default)
    {
        var query = db.PurchaseReturns.AsNoTracking().Include(r => r.Lines)
            .Where(r => r.Status == PurchaseReturnStatus.Returned && r.SupplierInvoiceId == null);
        if (supplierId is { } id)
        {
            query = query.Where(r => r.SupplierId == id);
        }

        var items = await query.OrderBy(r => r.ReturnDate).ThenBy(r => r.Id).ToListAsync(ct);
        var supplierIds = items.Select(r => r.SupplierId).Distinct().ToList();
        var suppliers = await db.Suppliers.AsNoTracking().Where(s => supplierIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        var warehouseIds = items.Select(r => r.WarehouseId).Distinct().ToList();
        var warehouses = await db.Warehouses.AsNoTracking().Where(w => warehouseIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Code + " " + w.Name, ct);
        var productIds = items.SelectMany(r => r.Lines).Select(l => l.ProductId).Distinct().ToList();
        var codes = await db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Code, ct);

        return items.Select(r => new UnpurchasedReturn(
            r.Id, r.ReturnNumber, r.ReturnDate, r.SupplierId, suppliers[r.SupplierId].Code, suppliers[r.SupplierId].Name, warehouses[r.WarehouseId],
            r.AmountExcludingTax, r.CalculateTax().Sum(t => t.TaxAmount),
            r.Lines.OrderBy(l => l.LineNo).Select(l => new UnpurchasedReturnLine(
                l.Id, l.LineNo, codes.GetValueOrDefault(l.ProductId, string.Empty), l.ProductName, l.Unit, l.Quantity, l.UnitPrice, l.Amount)).ToList()))
            .ToList();
    }

    /// <summary>
    /// 新規登録の画面の初期値を作る。仕入先の未仕入の入荷・返品をすべて選んだ状態にして、請求数量・単価は入荷・返品（暫定）の値にする。
    /// 支払期日は、仕入先の締日・支払日から求める。
    /// </summary>
    /// <param name="supplierId">仕入先の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>入力内容と、選べる未仕入の入荷・返品。</returns>
    /// <exception cref="NotFoundException">仕入先がないとき。</exception>
    public async Task<(SupplierInvoiceInput Input, IReadOnlyList<UnpurchasedReceiving> Receivings, IReadOnlyList<UnpurchasedReturn> Returns)> NewInputAsync(int supplierId, CancellationToken ct = default)
    {
        var supplier = await db.Suppliers.AsNoTracking().SingleOrDefaultAsync(s => s.Id == supplierId, ct)
            ?? throw NotFoundException.For<Supplier>(supplierId);
        var receivings = await UnpurchasedAsync(supplierId, ct);
        var returns = await UnpurchasedReturnsAsync(supplierId, ct);
        var today = timeProvider.Today();
        var input = new SupplierInvoiceInput
        {
            SupplierId = supplierId, InvoiceDate = today, DueDate = supplier.PaymentDueDateFor(new ClosingDay(supplier.ClosingDayValue).ClosingDateFor(today)),
            ReceivingIds = receivings.Select(r => r.Id).ToList(),
            Lines = receivings.SelectMany(r => r.Lines).Select(l => new InvoiceLineInput
            {
                ReceivingLineId = l.ReceivingLineId, Quantity = l.AcceptedQuantity, UnitPrice = l.UnitPrice,
            }).ToList(),
            ReturnIds = returns.Select(r => r.Id).ToList(),
            ReturnLines = returns.SelectMany(r => r.Lines).Select(l => new InvoiceReturnLineInput
            {
                ReturnLineId = l.ReturnLineId, Quantity = l.Quantity, UnitPrice = l.UnitPrice,
            }).ToList(),
            FreeLines = [new InvoiceFreeLineInput()],
        };
        return (input, receivings, returns);
    }

    /// <summary>費用の勘定科目（入荷に結びつかない行で選べる科目）を、コード順で返す。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>勘定科目の Id と表示。</returns>
    public async Task<IReadOnlyList<(int Id, string Label)>> ExpenseAccountsAsync(CancellationToken ct = default)
        => (await db.Accounts.AsNoTracking().Where(a => a.Category == AccountCategory.Expense).OrderBy(a => a.Code)
            .Select(a => new { a.Id, a.Code, a.Name }).ToListAsync(ct)).Select(a => (a.Id, $"{a.Code} {a.Name}")).ToList();

    /// <summary>入力中の請求書の合計と消費税を計算する（画面のプレビュー用）。入力が済んでいない行は無視する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>合計と税額。</returns>
    public async Task<SalesOrderTotals> PreviewTotalsAsync(SupplierInvoiceInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var supplier = await db.Suppliers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == input.SupplierId, ct);
        var settings = await SettingsForAsync(supplier, ct);
        var invoiceDate = input.InvoiceDate ?? timeProvider.Today();
        var lines = new List<TaxableLine>();
        try
        {
            var receivings = await db.Receivings.AsNoTracking().Include(r => r.Lines)
                .Where(r => input.ReceivingIds.Contains(r.Id)).ToListAsync(ct);
            foreach (var receiving in receivings)
            {
                foreach (var source in receiving.Lines)
                {
                    var entered = input.Lines.FirstOrDefault(l => l.ReceivingLineId == source.Id);
                    if (entered is not { Quantity: > 0 and <= 999_999, UnitPrice: >= 0 and <= 999_999_999 })
                    {
                        continue;
                    }

                    var amount = entered.Amount ?? Rounding.ToYen(entered.Quantity!.Value * entered.UnitPrice!.Value, settings.AmountRounding);
                    lines.Add(new TaxableLine(amount, TaxRateTable.Get(source.TaxCategory, receiving.ReceivingDate)));
                }
            }

            var returns = await db.PurchaseReturns.AsNoTracking().Include(r => r.Lines)
                .Where(r => input.ReturnIds.Contains(r.Id)).ToListAsync(ct);
            foreach (var purchaseReturn in returns)
            {
                foreach (var source in purchaseReturn.Lines)
                {
                    var entered = input.ReturnLines.FirstOrDefault(l => l.ReturnLineId == source.Id);
                    if (entered is not { Quantity: > 0 and <= 999_999, UnitPrice: >= 0 and <= 999_999_999 })
                    {
                        continue;
                    }

                    var amount = entered.Amount ?? Rounding.ToYen(entered.Quantity!.Value * entered.UnitPrice!.Value, settings.AmountRounding);
                    lines.Add(new TaxableLine(-amount, TaxRateTable.Get(source.TaxCategory, purchaseReturn.ReturnDate)));
                }
            }

            foreach (var free in input.FreeLines.Where(l => l is { Amount: not null and not 0 } && TaxCategoryRules.ForProduct.Contains(l.TaxCategory)))
            {
                lines.Add(new TaxableLine(free.Amount!.Value, TaxRateTable.Get(free.TaxCategory, invoiceDate)));
            }
        }
        catch (DomainException)
        {
            // 日付に税率がない（制度より前の日付）。プレビューは出さず、登録のときに知らせる。
            return new SalesOrderTotals(SalesTax.Calculate([], settings), settings);
        }

        return new SalesOrderTotals(SalesTax.Calculate(lines, settings, SalesPosting.Entered(input.TaxAdjustments)), settings);
    }

    /// <summary>
    /// 請求書を登録して、仕入を確定する。同じ送信番号の2回目は、登録せずに登録済みの Id を返す。
    /// 同じトランザクションで、確定の仕訳（差があるとき）を作り、入荷を仕入済みにして、原価単価を更新する。
    /// </summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>請求書の Id。</returns>
    /// <exception cref="DomainException">仕入先・入荷・明細・数量・消費税・日付が正しくないとき。</exception>
    public async Task<int> CreateAsync(SupplierInvoiceInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (await submissions.FindAsync(input.SubmissionToken, SubmissionKind.SupplierInvoice, ct) is { } existing)
        {
            return existing;
        }

        var supplierId = input.SupplierId ?? throw new DomainException("仕入先を選択してください。");
        var invoiceDate = input.InvoiceDate ?? throw new DomainException("請求日を入力してください。");
        var dueDate = input.DueDate ?? throw new DomainException("支払期日を入力してください。");
        if (invoiceDate < EarliestDate || invoiceDate > timeProvider.Today())
        {
            throw new DomainException("請求日には、2000年1月1日から今日までの日付を入力してください。");
        }

        var supplier = await db.Suppliers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == supplierId, ct)
            ?? throw new DomainException("選択した仕入先は使えません。");
        var settings = await SettingsForAsync(supplier, ct);
        var accounts = await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Code, a => a.Id, ct);
        var expenseIds = await db.Accounts.AsNoTracking().Where(a => a.Category == AccountCategory.Expense).Select(a => a.Id).ToListAsync(ct);
        var invoiceNumber = await numbers.NextAsync(DocumentType.SupplierInvoice, ct);
        var journalNumber = await numbers.NextAsync(DocumentType.Journal, ct);
        SupplierInvoice? saved = null;

        return await submissions.SaveAsync(
            async () =>
            {
                try
                {
                    await db.ExecuteInTransactionAsync(
                        async token =>
                        {
                            var ids = input.ReceivingIds.Distinct().ToList();
                            var receivings = await db.Receivings.Include(r => r.Lines).Where(r => ids.Contains(r.Id)).OrderBy(r => r.Id).ToListAsync(token);
                            if (receivings.Count != ids.Count)
                            {
                                throw new DomainException("選んだ入荷が見つかりません。画面を開き直してください。");
                            }

                            var returnIds = input.ReturnIds.Distinct().ToList();
                            var returns = await db.PurchaseReturns.Include(r => r.Lines).Where(r => returnIds.Contains(r.Id)).OrderBy(r => r.Id).ToListAsync(token);
                            if (returns.Count != returnIds.Count)
                            {
                                throw new DomainException("選んだ返品が見つかりません。画面を開き直してください。");
                            }

                            var supplierNumber = input.SupplierInvoiceNumber?.Trim() ?? string.Empty;
                            if (await db.SupplierInvoices.AnyAsync(
                                    i => i.SupplierId == supplierId && i.SupplierInvoiceNumber == supplierNumber && i.Status == SupplierInvoiceStatus.Confirmed, token))
                            {
                                throw new DomainException($"仕入先の請求書番号「{supplierNumber}」は、すでに登録されています。");
                            }

                            var lineIds = receivings.SelectMany(r => r.Lines).Where(l => l.AcceptedQuantity > 0).Select(l => l.Id).ToHashSet();
                            var linked = input.Lines.Where(l => lineIds.Contains(l.ReceivingLineId))
                                .Select(l => new InvoiceReceivingLineSpec(l.ReceivingLineId, l.Quantity ?? 0, l.UnitPrice ?? -1, l.Amount)).ToList();
                            var returnLineIds = returns.SelectMany(r => r.Lines).Select(l => l.Id).ToHashSet();
                            var returnLines = input.ReturnLines.Where(l => returnLineIds.Contains(l.ReturnLineId))
                                .Select(l => new InvoiceReturnLineSpec(l.ReturnLineId, l.Quantity ?? 0, l.UnitPrice ?? -1, l.Amount)).ToList();
                            var free = input.FreeLines.Where(l => !l.IsBlank).Select(l =>
                            {
                                if (l.AccountId is not { } accountId || !expenseIds.Contains(accountId))
                                {
                                    throw new DomainException("入荷に結びつかない行の勘定科目は、費用の科目から選んでください。");
                                }

                                return new InvoiceFreeLineSpec(accountId, l.Description ?? string.Empty, l.TaxCategory, l.Amount ?? 0);
                            }).ToList();

                            var invoice = SupplierInvoice.Register(
                                invoiceNumber, supplierId, supplierNumber, invoiceDate, dueDate, input.Note, settings, receivings, returns, linked, returnLines, free,
                                SalesPosting.Entered(input.TaxAdjustments),
                                i => ConfirmationJournal(i, journalNumber, supplier.Name, accounts));
                            await UpdateCostPricesAsync(invoice, token);

                            db.SupplierInvoices.Add(invoice);
                            submissions.Record(input.SubmissionToken, SubmissionKind.SupplierInvoice, invoiceNumber);
                            await db.SaveChangesAsync(token);
                            saved = invoice;
                            return 0;
                        },
                        async token => await db.SupplierInvoices.AnyAsync(i => i.InvoiceNumber == invoiceNumber, token),
                        ct);
                }
                catch (DbUpdateConcurrencyException ex)
                {
                    throw new ConcurrencyException("同じ入荷・返品が、同時に仕入として確定されました。画面を開き直してから、もう一度登録してください。", ex);
                }
                catch (DbUpdateException ex) when (ex.InnerException?.Message.Contains("IX_SupplierInvoices_SupplierId_SupplierInvoiceNumber", StringComparison.Ordinal) == true)
                {
                    throw new DomainException($"仕入先の請求書番号「{input.SupplierInvoiceNumber?.Trim()}」は、すでに登録されています。");
                }
            },
            input.SubmissionToken, SubmissionKind.SupplierInvoice, () => saved!.Id, ct);
    }

    /// <summary>
    /// 請求書を取り消す。入荷を未仕入に戻し、確定の仕訳の赤仕訳を作る（原価単価は戻さない）。
    /// </summary>
    /// <param name="id">請求書の Id。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    /// <exception cref="DomainException">取消済みのとき。</exception>
    public async Task CancelAsync(int id, string rowVersion, CancellationToken ct = default)
    {
        var current = await db.SupplierInvoices.AsNoTracking().Where(i => i.Id == id).Select(i => (SupplierInvoiceStatus?)i.Status).SingleOrDefaultAsync(ct);
        if (current is null)
        {
            throw NotFoundException.For<SupplierInvoice>(id);
        }

        if (current != SupplierInvoiceStatus.Confirmed)
        {
            // 仕訳番号を使う前に確かめる（欠番を作らない）。
            throw new DomainException("この請求書は取り消し済みです。");
        }

        var journalNumber = await numbers.NextAsync(DocumentType.Journal, ct);
        try
        {
            await db.ExecuteInTransactionAsync(
                async token =>
                {
                    var invoice = await db.SupplierInvoices.Include(i => i.Lines).Include(i => i.JournalEntry!).ThenInclude(j => j.Lines)
                        .SingleAsync(i => i.Id == id, token);
                    var receivings = await db.Receivings.Where(r => r.SupplierInvoiceId == id).ToListAsync(token);
                    var returns = await db.PurchaseReturns.Where(r => r.SupplierInvoiceId == id).ToListAsync(token);
                    invoice.Cancel(receivings, returns, j => j.Reverse(journalNumber, invoice.InvoiceDate, $"仕入の取消（元 {j.EntryNumber}）"));
                    db.SetOriginalRowVersion(invoice, rowVersion);
                    db.MarkModified(invoice);
                    await db.SaveChangesAsync(token);
                    return 0;
                },
                async token => await db.SupplierInvoices.AnyAsync(i => i.Id == id && i.Status == SupplierInvoiceStatus.Cancelled, token),
                ct);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyException("他のユーザーが先に更新しました。画面を開き直してから、もう一度操作してください。", ex);
        }
    }

    /// <summary>
    /// 確定の仕訳。入荷のときに計上した暫定の額と、請求書の額の差を仕訳にする。
    /// 仕入価格差異と消費税の差（請求が高いと借方）、入荷に結びつかない行（借方。値引きは貸方）、買掛金（請求が高いと貸方。補助は仕入先）。差がなければ作らない。
    /// </summary>
    /// <param name="invoice">請求書。</param>
    /// <param name="number">仕訳番号。</param>
    /// <param name="supplierName">仕入先名。</param>
    /// <param name="accounts">勘定科目のコードと Id。</param>
    /// <returns>仕訳（差がなければ null）。</returns>
    private static JournalEntry? ConfirmationJournal(SupplierInvoice invoice, string number, string supplierName, Dictionary<string, int> accounts)
    {
        var lines = new List<JournalLine>();
        AddSigned(lines, accounts[SystemAccountCodes.PurchasePriceVariance], invoice.PriceVariance);
        foreach (var free in invoice.Lines.Where(l => l.AccountId != null))
        {
            AddSigned(lines, free.AccountId!.Value, free.Amount);
        }

        AddSigned(lines, accounts[SystemAccountCodes.ProvisionalTaxPaid], invoice.TaxVariance);
        AddSigned(lines, accounts[SystemAccountCodes.AccountsPayable], -invoice.PayableAdjustment, invoice.SupplierId);
        return lines.Count == 0
            ? null
            : JournalEntry.Create(
                JournalSourceType.SupplierInvoice, number, invoice.InvoiceDate, $"仕入 {invoice.InvoiceNumber}（{supplierName} {invoice.SupplierInvoiceNumber}）", lines);
    }

    /// <summary>金額の向きに合わせて、借方（プラス）か貸方（マイナス）の仕訳行を足す。0 は足さない。</summary>
    /// <param name="lines">仕訳の行。</param>
    /// <param name="accountId">勘定科目の Id。</param>
    /// <param name="amount">借方ならプラス、貸方ならマイナスの金額。</param>
    /// <param name="supplierId">補助の仕入先の Id。</param>
    private static void AddSigned(List<JournalLine> lines, int accountId, decimal amount, int? supplierId = null)
    {
        if (amount > 0)
        {
            lines.Add(JournalLine.OfDebit(accountId, amount, supplierId: supplierId));
        }
        else if (amount < 0)
        {
            lines.Add(JournalLine.OfCredit(accountId, -amount, supplierId: supplierId));
        }
    }

    /// <summary>
    /// 確定した商品の原価単価を、更新方法に従って更新する（固定・先入先出は更新しない）。
    /// 原価単価の列だけを1文の UPDATE で行い、商品の Id の昇順で更新する（商品の行バージョンも変わるので、開いたままの編集画面からの保存は、競合として断られる）。
    /// 最終仕入は請求書の最後の行の単価（返品の行は使わない）（基準単位あたり）、移動平均は確定前の在庫（全倉庫の合計から、確定する入荷の分を除き、確定する返品の分を足し戻す）で加重平均する。
    /// </summary>
    /// <param name="invoice">確定する請求書。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task UpdateCostPricesAsync(SupplierInvoice invoice, CancellationToken ct)
    {
        var productIds = invoice.Lines.Where(l => l.ReceivingLineId != null).Select(l => l.ProductId!.Value).Distinct().OrderBy(id => id).ToList();
        var products = await db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id))
            .Select(p => new { p.Id, p.CostUpdateMethod, p.CostPrice }).ToDictionaryAsync(p => p.Id, ct);
        foreach (var productId in productIds)
        {
            var product = products[productId];
            var lines = invoice.Lines.Where(l => l.ReceivingLineId != null && l.ProductId == productId).OrderBy(l => l.LineNo).ToList();
            var quantity = lines.Sum(l => l.BaseQuantity);

            // この請求書で確定する返品の数量（赤伝の行は数量がマイナス）。返品は今の在庫からすでに引かれているので、確定前の在庫には足し戻す。
            var returned = -invoice.Lines.Where(l => l.PurchaseReturnLineId != null && l.ProductId == productId).Sum(l => l.BaseQuantity);
            decimal? price = product.CostUpdateMethod switch
            {
                CostUpdateMethod.LastPurchase => Math.Round(lines[^1].UnitPrice / lines[^1].ConversionQuantity, Product.CostPriceDecimalPlaces, MidpointRounding.AwayFromZero),
                CostUpdateMethod.MovingAverage when quantity > 0 => await MovingAveragePriceAsync(productId, product.CostPrice, quantity, returned, lines.Sum(l => l.Amount), ct),
                _ => null,
            };
            if (price is { } value && value >= 0 && value <= Product.MaxCostPrice && value != product.CostPrice)
            {
                await db.Products.Where(p => p.Id == productId).ExecuteUpdateAsync(s => s.SetProperty(p => p.CostPrice, value), ct);
            }
        }
    }

    /// <summary>移動平均の原価単価（小数3桁に四捨五入）。確定前の在庫数量は、全倉庫の合計から確定する数量を引き、確定する返品の数量を足し戻して、0未満は0にする。</summary>
    /// <param name="productId">商品の Id。</param>
    /// <param name="costPrice">今の原価単価。</param>
    /// <param name="quantity">確定する入荷の数量（基準単位）。</param>
    /// <param name="returned">同じ請求書で確定する返品の数量（基準単位、正の数）。</param>
    /// <param name="amount">確定する入荷の金額（税抜）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>新しい原価単価。</returns>
    private async Task<decimal> MovingAveragePriceAsync(int productId, decimal costPrice, decimal quantity, decimal returned, decimal amount, CancellationToken ct)
    {
        var onHand = await db.InventoryBalances.Where(b => b.ProductId == productId).SumAsync(b => (decimal?)b.Quantity, ct) ?? 0;
        var before = Math.Max(0, onHand - quantity + returned);
        return Math.Round((costPrice * before + amount) / (before + quantity), Product.CostPriceDecimalPlaces, MidpointRounding.AwayFromZero);
    }

    /// <summary>請求書に使う設定。仕入先の指定、なければ会社の設定から決める。消費税は、税率ごとに1回端数処理する（伝票単位）。</summary>
    /// <param name="supplier">仕入先。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>税と端数処理の設定。</returns>
    private async Task<TradeSettings> SettingsForAsync(Supplier? supplier, CancellationToken ct)
    {
        var company = await db.CompanyProfiles.AsNoTracking().OrderBy(p => p.Id).FirstOrDefaultAsync(ct);
        return new TradeSettings(
            TaxCalculationUnit.Slip,
            supplier?.TaxRounding ?? company?.TaxRounding ?? TradeSettings.Default.TaxRounding,
            company?.AmountRounding ?? TradeSettings.Default.AmountRounding);
    }
}
