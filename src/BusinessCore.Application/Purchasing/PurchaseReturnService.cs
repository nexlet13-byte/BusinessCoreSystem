using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Accounting;
using BusinessCore.Application.Common;
using BusinessCore.Application.Lookup;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Inventory;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Purchasing;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Purchasing;

/// <summary>
/// 仕入返品の登録・取消・照会。返品した数量を在庫から出し（今の平均単価で払い出す）、買掛金を暫定の単価で減らす。
/// 買掛金から減らす額と在庫から出す額の差は、仕入価格差異に出す。仕入先の赤伝は、請求書（仕入の確定）で突き合わせて確定する。
/// 誤りは、取り消して登録し直す。
/// </summary>
/// <param name="db">データベース。</param>
/// <param name="numbers">伝票番号の採番。</param>
/// <param name="ledger">在庫の台帳。</param>
/// <param name="submissions">二重登録の防止。</param>
/// <param name="journals">仕訳の表示。</param>
/// <param name="timeProvider">現在日時。</param>
public sealed class PurchaseReturnService(
    IAppDbContext db, IDocumentNumberGenerator numbers, IInventoryLedger ledger, SubmissionGuard submissions, JournalService journals,
    TimeProvider timeProvider)
{
    /// <summary>一覧の1ページの件数。</summary>
    private const int PageSize = 20;

    /// <summary>画面の入力欄の、数量の上限。</summary>
    private const decimal MaxQuantity = 999_999m;

    /// <summary>画面の入力欄の、単価の上限。</summary>
    private const decimal MaxUnitPrice = 999_999_999m;

    /// <summary>返品日の下限。</summary>
    private static readonly DateOnly EarliestDate = new(2000, 1, 1);

    /// <summary>返品の一覧を、新しい順で返す（取り消したものを含む）。</summary>
    /// <param name="search">検索条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧の1ページ分。</returns>
    public async Task<PagedResult<PurchaseReturnListItem>> SearchAsync(PurchaseReturnSearch search, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(search);
        var query =
            from r in db.PurchaseReturns.AsNoTracking()
            join s in db.Suppliers.AsNoTracking() on r.SupplierId equals s.Id
            join w in db.Warehouses.AsNoTracking() on r.WarehouseId equals w.Id
            select new { Return = r, Supplier = s, Warehouse = w };

        var number = MasterLookupService.NormalizeCode(search.ReturnNumber);
        if (number.Length > 0)
        {
            query = query.Where(x => x.Return.ReturnNumber.Contains(number));
        }

        var supplierCode = MasterLookupService.NormalizeCode(search.SupplierCode);
        if (supplierCode.Length > 0)
        {
            query = query.Where(x => x.Supplier.Code == supplierCode);
        }

        if (search.Status is { } status)
        {
            query = query.Where(x => x.Return.Status == status);
        }

        if (search.From is { } from)
        {
            query = query.Where(x => x.Return.ReturnDate >= from);
        }

        if (search.To is { } to)
        {
            query = query.Where(x => x.Return.ReturnDate <= to);
        }

        return await query
            .OrderByDescending(x => x.Return.ReturnDate).ThenByDescending(x => x.Return.Id)
            .Select(x => new PurchaseReturnListItem(
                x.Return.Id, x.Return.ReturnNumber, x.Return.ReturnDate, x.Supplier.Name, x.Warehouse.Code + " " + x.Warehouse.Name,
                x.Return.Lines.Sum(l => l.Amount), x.Return.Status))
            .ToPagedResultAsync(search.Page, PageSize, ct);
    }

    /// <summary>一覧を開いたときの検索条件。返品日は1ヵ月前から当日まで。</summary>
    /// <returns>検索条件。</returns>
    public PurchaseReturnSearch DefaultSearch()
    {
        var today = timeProvider.Today();
        return new PurchaseReturnSearch(From: today.AddMonths(-1), To: today);
    }

    /// <summary>返品の詳細を返す。</summary>
    /// <param name="id">返品の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>詳細。</returns>
    /// <exception cref="NotFoundException">返品がないとき。</exception>
    public async Task<PurchaseReturnDetail> GetDetailAsync(int id, CancellationToken ct = default)
    {
        var item = await db.PurchaseReturns.AsNoTracking()
            .Include(r => r.Lines).Include(r => r.JournalEntry!).ThenInclude(j => j.Lines)
            .Include(r => r.CancelJournalEntry!).ThenInclude(j => j.Lines)
            .SingleOrDefaultAsync(r => r.Id == id, ct)
            ?? throw NotFoundException.For<PurchaseReturn>(id);
        var supplier = await db.Suppliers.AsNoTracking().SingleAsync(s => s.Id == item.SupplierId, ct);
        var warehouse = await db.Warehouses.AsNoTracking().Where(w => w.Id == item.WarehouseId).Select(w => w.Code + " " + w.Name).SingleAsync(ct);
        var productIds = item.Lines.Select(l => l.ProductId).ToList();
        var codes = await db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Code, ct);

        var entries = new List<JournalEntry> { item.JournalEntry! };
        if (item.CancelJournalEntry is not null)
        {
            entries.Add(item.CancelJournalEntry);
        }

        var views = await journals.ToViewsAsync(entries, ct);
        var invoice = item.SupplierInvoiceId is { } invoiceId
            ? await db.SupplierInvoices.AsNoTracking().Where(i => i.Id == invoiceId).Select(i => new { i.Id, i.InvoiceNumber }).SingleAsync(ct)
            : null;
        return new PurchaseReturnDetail(
            item.Id, item.ReturnNumber, item.ReturnDate, supplier.Code, supplier.Name, warehouse, item.Note, item.Status,
            item.Lines.OrderBy(l => l.LineNo).Select(l => new PurchaseReturnLineDetail(
                l.LineNo, codes.GetValueOrDefault(l.ProductId, string.Empty), l.ProductName, l.Unit, l.Quantity, l.ConversionQuantity,
                l.BaseUnit, l.UnitPrice, l.TaxCategory, l.Amount, l.IssuedAmount)).ToList(),
            new SalesOrderTotals(item.CalculateTax(), item.Settings), views[0], views.Count > 1 ? views[1] : null,
            item.CreatedBy, BusinessCalendar.ToJapanTime(item.CreatedAt), Convert.ToBase64String(item.RowVersion),
            invoice is null ? null : (invoice.Id, invoice.InvoiceNumber));
    }

    /// <summary>新規登録の画面の初期値を作る（返品日は今日、倉庫は会社の既定）。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>入力内容。</returns>
    public async Task<PurchaseReturnInput> NewInputAsync(CancellationToken ct = default)
        => new()
        {
            ReturnDate = timeProvider.Today(),
            WarehouseId = (await db.CompanyProfiles.AsNoTracking().OrderBy(p => p.Id).FirstOrDefaultAsync(ct))?.DefaultWarehouseId,
            Lines = [new PurchaseReturnLineInput()],
        };

    /// <summary>
    /// 返品を登録する。同じ送信番号の2回目は、登録せずに登録済みの Id を返す。
    /// 返品した数量を在庫から出し（足りなければ断る）、仕訳を作る。
    /// </summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>返品の Id。</returns>
    /// <exception cref="DomainException">仕入先・倉庫・商品・数量・単価・返品日が正しくないとき、在庫が足りないとき。</exception>
    public async Task<int> CreateAsync(PurchaseReturnInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (await submissions.FindAsync(input.SubmissionToken, SubmissionKind.PurchaseReturn, ct) is { } existing)
        {
            return existing;
        }

        var supplierId = input.SupplierId ?? throw new DomainException("仕入先を選択してください。");
        var warehouseId = input.WarehouseId ?? throw new DomainException("出庫元の倉庫を選択してください。");
        var date = input.ReturnDate ?? throw new DomainException("返品日を入力してください。");
        if (date < EarliestDate || date > timeProvider.Today())
        {
            throw new DomainException("返品日には、2000年1月1日から今日までの日付を入力してください。");
        }

        var supplier = await db.Suppliers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == supplierId, ct);
        if (supplier is null || !supplier.IsActive)
        {
            throw new DomainException("選択した仕入先は使えません。");
        }

        var warehouse = await db.Warehouses.AsNoTracking().FirstOrDefaultAsync(w => w.Id == warehouseId, ct);
        if (warehouse is null || !warehouse.IsActive)
        {
            throw new DomainException("選択した倉庫は使えません。");
        }

        var settings = await SettingsForAsync(supplier, ct);
        var accounts = await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Code, a => a.Id, ct);
        var returnNumber = await numbers.NextAsync(DocumentType.PurchaseReturn, ct);
        var journalNumber = await numbers.NextAsync(DocumentType.Journal, ct);
        PurchaseReturn? saved = null;

        return await submissions.SaveAsync(
            async () =>
            {
                await db.ExecuteInTransactionAsync(
                    async token =>
                    {
                        var specs = await BuildLinesAsync(input.Lines, token);
                        var item = PurchaseReturn.Register(returnNumber, supplierId, warehouseId, date, input.Note, specs, settings);

                        // 在庫の行は、商品の昇順で更新する（同時に登録・払出しても、行をロックする順番がそろう）。
                        foreach (var line in item.Lines.OrderBy(l => l.ProductId).ThenBy(l => l.LineNo))
                        {
                            item.RecordIssued(line.LineNo, await IssueLineAsync(line, warehouseId, date, returnNumber, token));
                        }

                        item.AttachJournal(JournalEntry.Create(
                            JournalSourceType.PurchaseReturn, journalNumber, date, $"仕入返品 {returnNumber}（{supplier.Name}）", JournalLines(item, accounts, supplierId)));
                        db.PurchaseReturns.Add(item);
                        submissions.Record(input.SubmissionToken, SubmissionKind.PurchaseReturn, returnNumber);
                        await db.SaveChangesAsync(token);
                        saved = item;
                        return 0;
                    },
                    async token => await db.JournalEntries.AnyAsync(j => j.EntryNumber == journalNumber, token),
                    ct);
            },
            input.SubmissionToken, SubmissionKind.PurchaseReturn, () => saved!.Id, ct);
    }

    /// <summary>1行ぶんの在庫を払い出す。在庫が足りないときは、どの行の商品かが分かる文にして断る。</summary>
    /// <param name="line">返品の行。</param>
    /// <param name="warehouseId">払い出す倉庫の Id。</param>
    /// <param name="date">返品日。</param>
    /// <param name="returnNumber">返品番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>払出の評価額。</returns>
    private async Task<decimal> IssueLineAsync(PurchaseReturnLine line, int warehouseId, DateOnly date, string returnNumber, CancellationToken ct)
    {
        try
        {
            return await ledger.IssueAsync(
                new InventoryMovementRequest(InventoryMovementKind.PurchaseReturn, date, line.ProductId, warehouseId, returnNumber, line.LineNo),
                line.BaseQuantity, ct);
        }
        catch (DomainException ex)
        {
            throw new DomainException($"{line.LineNo}行目「{line.ProductName}」：{ex.Message}");
        }
    }

    /// <summary>返品を取り消す。出した数量を、出したときの評価額で在庫に戻し、仕訳の赤仕訳を作る。</summary>
    /// <param name="id">返品の Id。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    /// <exception cref="DomainException">取消済み、または仕入を確定しているとき。</exception>
    public async Task CancelAsync(int id, string rowVersion, CancellationToken ct = default)
    {
        var current = await db.PurchaseReturns.AsNoTracking().Where(r => r.Id == id).Select(r => r.Status).SingleOrDefaultAsync(ct);
        if (current == default)
        {
            throw NotFoundException.For<PurchaseReturn>(id);
        }

        if (current != PurchaseReturnStatus.Returned)
        {
            // 仕訳番号を使う前に確かめる（欠番を作らない）。
            throw new DomainException("この返品は取り消し済みです。");
        }

        var journalNumber = await numbers.NextAsync(DocumentType.Journal, ct);
        try
        {
            await db.ExecuteInTransactionAsync(
                async token =>
                {
                    var item = await db.PurchaseReturns
                        .Include(r => r.Lines).Include(r => r.JournalEntry!).ThenInclude(j => j.Lines)
                        .SingleAsync(r => r.Id == id, token);
                    item.Cancel(j => j.Reverse(journalNumber, item.ReturnDate, $"仕入返品の取消（元 {j.EntryNumber}）"));
                    db.SetOriginalRowVersion(item, rowVersion);

                    foreach (var line in item.Lines.OrderBy(l => l.ProductId).ThenBy(l => l.LineNo))
                    {
                        await ledger.ReceiveAsync(
                            new InventoryMovementRequest(InventoryMovementKind.PurchaseReturnCancel, item.ReturnDate, line.ProductId, item.WarehouseId, item.ReturnNumber, line.LineNo),
                            line.BaseQuantity, line.IssuedAmount, token);
                    }

                    await db.SaveChangesAsync(token);
                    return 0;
                },
                async token => await db.JournalEntries.AnyAsync(j => j.EntryNumber == journalNumber, token),
                ct);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyException("他のユーザーが先に更新しました。画面を開き直してから、もう一度操作してください。", ex);
        }
    }

    /// <summary>入力中の明細から合計を計算する（画面のプレビュー用）。入力が済んでいない行は無視する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>合計と税額。</returns>
    public async Task<SalesOrderTotals> PreviewTotalsAsync(PurchaseReturnInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var supplier = await db.Suppliers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == input.SupplierId, ct);
        var settings = await SettingsForAsync(supplier, ct);
        var date = input.ReturnDate ?? timeProvider.Today();
        var productIds = input.Lines.Select(l => l.ProductId).OfType<int>().Distinct().ToList();
        var categories = await db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.TaxCategory, ct);
        var lines = new List<TaxableLine>();
        foreach (var l in input.Lines)
        {
            if (l is not { ProductId: { } productId, Quantity: > 0 and <= MaxQuantity, UnitPrice: >= 0 and <= MaxUnitPrice } || !categories.TryGetValue(productId, out var category))
            {
                continue;
            }

            try
            {
                lines.Add(new TaxableLine(Rounding.ToYen(l.Quantity!.Value * l.UnitPrice!.Value, settings.AmountRounding), TaxRateTable.Get(category, date)));
            }
            catch (DomainException)
            {
                // 返品日に税率がない（制度より前の日付）。プレビューは出さず、登録のときに、日付のエラーとして知らせる。
                return new SalesOrderTotals(SalesTax.Calculate([], settings), settings);
            }
        }

        return new SalesOrderTotals(SalesTax.Calculate(lines, settings), settings);
    }

    /// <summary>入力した明細を、保存する内容にする。商品・単位をマスタで確かめる。</summary>
    /// <param name="input">入力した明細。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>明細の内容。</returns>
    private async Task<List<PurchaseReturnLineSpec>> BuildLinesAsync(List<PurchaseReturnLineInput> input, CancellationToken ct)
    {
        var productIds = input.Select(l => l.ProductId).OfType<int>().Distinct().ToList();
        var products = await db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var extraUnits = await db.ProductUnits.AsNoTracking().Where(u => productIds.Contains(u.ProductId)).ToListAsync(ct);
        var unitIds = products.Values.Select(p => p.UnitId).Concat(extraUnits.Select(u => u.UnitId)).Distinct().ToList();
        var units = await db.Units.AsNoTracking().Where(u => unitIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);

        var specs = new List<PurchaseReturnLineSpec>();
        for (var i = 0; i < input.Count; i++)
        {
            var line = input[i];
            var lineNo = i + 1;
            if (line.ProductId is not { } productId || !products.TryGetValue(productId, out var product))
            {
                throw new DomainException($"{lineNo}行目：商品を選択してください。");
            }

            if (!product.IsActive)
            {
                throw new DomainException($"{lineNo}行目：選択した商品は使えません。");
            }

            if (product.InventoryControl == InventoryControl.None)
            {
                throw new DomainException($"{lineNo}行目：在庫を管理しない商品は返品できません。");
            }

            var baseUnit = units[product.UnitId];
            var (unit, conversion) = PurchaseOrderService.ChooseUnit(
                line.ProductUnit, line.ConversionQuantity, lineNo, null, 1, baseUnit, product.Id, extraUnits, units);
            specs.Add(new PurchaseReturnLineSpec(
                product.Id, product.Name, unit, baseUnit, conversion, line.Quantity ?? 0, line.UnitPrice ?? -1, product.TaxCategory));
        }

        return specs;
    }

    /// <summary>
    /// 返品の仕訳の明細。借方は買掛金（税込。補助は仕入先）、貸方は商品（出した評価額）と仮払消費税。
    /// 買掛金から減らす額（税抜）と出した評価額の差は、仕入価格差異（買掛金のほうが大きければ貸方、小さければ借方）。
    /// </summary>
    /// <param name="item">返品。</param>
    /// <param name="accounts">勘定科目のコードと Id。</param>
    /// <param name="supplierId">仕入先の Id。</param>
    /// <returns>仕訳の明細。</returns>
    private static List<JournalLine> JournalLines(PurchaseReturn item, Dictionary<string, int> accounts, int supplierId)
    {
        var excluding = item.AmountExcludingTax;
        var issued = item.IssuedAmount;
        var tax = item.CalculateTax().Sum(t => t.TaxAmount);
        var lines = new List<JournalLine> { JournalLine.OfDebit(accounts[SystemAccountCodes.AccountsPayable], excluding + tax, supplierId: supplierId) };
        if (issued > 0)
        {
            lines.Add(JournalLine.OfCredit(accounts[SystemAccountCodes.Merchandise], issued));
        }

        if (tax > 0)
        {
            lines.Add(JournalLine.OfCredit(accounts[SystemAccountCodes.ProvisionalTaxPaid], tax));
        }

        var variance = excluding - issued;
        if (variance > 0)
        {
            lines.Add(JournalLine.OfCredit(accounts[SystemAccountCodes.PurchasePriceVariance], variance));
        }
        else if (variance < 0)
        {
            lines.Add(JournalLine.OfDebit(accounts[SystemAccountCodes.PurchasePriceVariance], -variance));
        }

        return lines;
    }

    /// <summary>返品に使う設定。仕入先の指定、なければ会社の設定から決める。消費税は、伝票ごとに端数処理する。</summary>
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
