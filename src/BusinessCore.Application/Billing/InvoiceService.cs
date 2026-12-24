using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Accounting;
using BusinessCore.Application.Common;
using BusinessCore.Application.Lookup;
using BusinessCore.Application.Reports;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Tax;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Billing;

/// <summary>請求書一覧の1行。</summary>
/// <param name="Id">主キー。</param>
/// <param name="InvoiceNumber">請求書番号。</param>
/// <param name="ClosingDate">締日。</param>
/// <param name="DueDate">支払期限。</param>
/// <param name="CustomerCode">得意先コード。</param>
/// <param name="CustomerName">得意先名。</param>
/// <param name="PreviousAmount">前回請求額。</param>
/// <param name="ReceiptAmount">入金額。</param>
/// <param name="SalesAmount">売上（税抜）。</param>
/// <param name="TaxAmount">消費税額。</param>
/// <param name="Status">状態。</param>
public sealed record InvoiceListItem(
    int Id, string InvoiceNumber, DateOnly ClosingDate, DateOnly DueDate, string CustomerCode, string CustomerName,
    decimal PreviousAmount, decimal ReceiptAmount, decimal SalesAmount, decimal TaxAmount, InvoiceStatus Status)
{
    /// <summary>今回請求額。</summary>
    public decimal BilledAmount => PreviousAmount - ReceiptAmount + SalesAmount + TaxAmount;
}

/// <summary>請求書に載せた売上伝票。</summary>
/// <param name="Id">伝票の Id。</param>
/// <param name="SlipNumber">伝票番号。</param>
/// <param name="SalesDate">売上日。</param>
/// <param name="CustomerName">得意先名。</param>
/// <param name="AmountExcludingTax">税抜金額。</param>
/// <param name="TaxAmount">消費税額。</param>
public sealed record InvoiceSlip(int Id, string SlipNumber, DateOnly SalesDate, string CustomerName, decimal AmountExcludingTax, decimal TaxAmount);

/// <summary>請求書に載せた入金。</summary>
/// <param name="Id">入金の Id。</param>
/// <param name="ReceiptNumber">入金番号。</param>
/// <param name="ReceiptDate">入金日。</param>
/// <param name="Categories">区分の名称の一覧。</param>
/// <param name="Total">合計。</param>
public sealed record InvoiceReceipt(int Id, string ReceiptNumber, DateOnly ReceiptDate, string Categories, decimal Total);

/// <summary>請求書の詳細。</summary>
/// <param name="Invoice">請求書。</param>
/// <param name="CustomerCode">得意先コード。</param>
/// <param name="CustomerName">得意先名。</param>
/// <param name="Slips">売上伝票。</param>
/// <param name="Receipts">入金。</param>
/// <param name="Journals">仕訳。</param>
/// <param name="CanCancel">締めを取り消せるか。</param>
/// <param name="RowVersion">行バージョン。</param>
public sealed record InvoiceDetail(
    Invoice Invoice, string CustomerCode, string CustomerName, IReadOnlyList<InvoiceSlip> Slips,
    IReadOnlyList<InvoiceReceipt> Receipts, IReadOnlyList<JournalView> Journals, bool CanCancel, string RowVersion);

/// <summary>請求書の照会と発行。</summary>
/// <param name="db">データベース。</param>
/// <param name="journals">仕訳の照会。</param>
/// <param name="renderer">PDF の描画。</param>
/// <param name="prints">印字するマスタの内容。</param>
public sealed class InvoiceService(
    IAppDbContext db, JournalService journals, IInvoiceRenderer renderer, PrintSnapshotFactory prints)
{
    /// <summary>請求書を検索する。</summary>
    /// <param name="invoiceNumber">請求書番号の一部。</param>
    /// <param name="customerCode">得意先コード。</param>
    /// <param name="from">締日の開始。</param>
    /// <param name="to">締日の終了。</param>
    /// <param name="page">ページ番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧の1ページ分。</returns>
    public Task<PagedResult<InvoiceListItem>> SearchAsync(
        string? invoiceNumber, string? customerCode, DateOnly? from, DateOnly? to, int page, CancellationToken ct = default)
    {
        var query =
            from i in db.Invoices.AsNoTracking()
            join c in db.Customers on i.CustomerId equals c.Id
            select new { Invoice = i, Customer = c };

        var number = DocumentNumbers.Upgrade(MasterLookupService.NormalizeCode(invoiceNumber));
        if (number.Length > 0)
        {
            query = query.Where(x => x.Invoice.InvoiceNumber.Contains(number));
        }

        var code = MasterLookupService.NormalizeCode(customerCode);
        if (code.Length > 0)
        {
            query = query.Where(x => x.Customer.Code == code);
        }

        if (from is { } f)
        {
            query = query.Where(x => x.Invoice.ClosingDate >= f);
        }

        if (to is { } t)
        {
            query = query.Where(x => x.Invoice.ClosingDate <= t);
        }

        return query
            .OrderByDescending(x => x.Invoice.InvoiceNumber)
            .Select(x => new InvoiceListItem(
                x.Invoice.Id, x.Invoice.InvoiceNumber, x.Invoice.ClosingDate, x.Invoice.DueDate, x.Customer.Code, x.Customer.Name,
                x.Invoice.PreviousAmount, x.Invoice.ReceiptAmount, x.Invoice.SalesAmount, x.Invoice.TaxAmount, x.Invoice.Status))
            .ToPagedResultAsync(page, cancellationToken: ct);
    }

    /// <summary>指定した請求書を、番号順に返す（締めた直後の結果の表示用）。</summary>
    /// <param name="ids">請求書の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>請求書の一覧。</returns>
    public async Task<IReadOnlyList<InvoiceListItem>> ListAsync(IReadOnlyList<int> ids, CancellationToken ct = default)
        => await (
            from i in db.Invoices.AsNoTracking()
            join c in db.Customers on i.CustomerId equals c.Id
            where ids.Contains(i.Id)
            orderby i.InvoiceNumber
            select new InvoiceListItem(
                i.Id, i.InvoiceNumber, i.ClosingDate, i.DueDate, c.Code, c.Name,
                i.PreviousAmount, i.ReceiptAmount, i.SalesAmount, i.TaxAmount, i.Status))
            .ToListAsync(ct);

    /// <summary>請求書の詳細を返す。</summary>
    /// <param name="id">請求書の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>詳細。</returns>
    public async Task<InvoiceDetail> GetDetailAsync(int id, CancellationToken ct = default)
    {
        var invoice = await FindAsync(id, ct);
        var customer = await db.Customers.AsNoTracking().SingleAsync(c => c.Id == invoice.CustomerId, ct);

        var slips = await (
            from s in db.SalesSlips.AsNoTracking()
            join c in db.Customers on s.CustomerId equals c.Id
            where s.InvoiceId == id
            orderby s.SalesDate, s.SlipNumber
            select new InvoiceSlip(s.Id, s.SlipNumber, s.SalesDate!.Value, c.Name, s.AmountExcludingTax, s.TaxAmount))
            .ToListAsync(ct);
        var receipts = (await db.Receipts.AsNoTracking().Include(r => r.Lines)
            .Where(r => r.InvoiceId == id)
            .OrderBy(r => r.ReceiptDate).ThenBy(r => r.ReceiptNumber)
            .ToListAsync(ct))
            .Select(r => new InvoiceReceipt(
                r.Id, r.ReceiptNumber, r.ReceiptDate,
                string.Join("・", r.Lines.OrderBy(l => l.LineNo).Select(l => l.CategoryName).Distinct()), r.Total))
            .ToList();

        var entries = new[] { invoice.JournalEntry, invoice.CancelJournalEntry }.OfType<Domain.Accounting.JournalEntry>().ToList();
        var newer = await db.Invoices.AnyAsync(
            i => i.CustomerId == invoice.CustomerId && i.Status == InvoiceStatus.Issued && i.Id != id
                && (i.ClosingDate > invoice.ClosingDate
                    || (i.ClosingDate == invoice.ClosingDate && string.Compare(i.InvoiceNumber, invoice.InvoiceNumber) > 0)),
            ct);

        return new InvoiceDetail(
            invoice, customer.Code, customer.Name, slips, receipts, await journals.ToViewsAsync(entries, ct),
            invoice.Status == InvoiceStatus.Issued && !newer, Convert.ToBase64String(invoice.RowVersion));
    }

    /// <summary>請求書の PDF。締めを取り消した請求書は発行できない。</summary>
    /// <param name="id">請求書の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>PDF のファイル。</returns>
    public async Task<ReportFile> CreatePdfAsync(int id, CancellationToken ct = default)
    {
        var model = await BuildAsync(id, ct);
        return new ReportFile($"{model.InvoiceNumber}.pdf", renderer.Render(model));
    }

    /// <summary>複数の請求書をまとめた PDF。請求番号の順に並べる。</summary>
    /// <param name="ids">請求書の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>PDF のファイル。</returns>
    public async Task<ReportFile> CreatePdfAsync(IReadOnlyList<int> ids, CancellationToken ct = default)
    {
        var targets = await ListAsync(ids, ct);
        if (targets.Count == 0)
        {
            throw new DomainException("発行する請求書がありません。");
        }

        var models = new List<InvoiceModel>();
        foreach (var target in targets)
        {
            models.Add(await BuildAsync(target.Id, ct));
        }

        var name = models.Count == 1 ? models[0].InvoiceNumber : $"{models[0].InvoiceNumber}-{models[^1].InvoiceNumber}";
        return new ReportFile($"{name}.pdf", renderer.Render(models));
    }

    /// <summary>請求書に印字する内容を組み立てる。</summary>
    /// <param name="id">請求書の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>請求書の内容。</returns>
    public async Task<InvoiceModel> BuildAsync(int id, CancellationToken ct = default)
    {
        var invoice = await FindAsync(id, ct);
        if (invoice.Status != InvoiceStatus.Issued)
        {
            throw new DomainException("締めを取り消した請求書は発行できません。");
        }

        var slips = await db.SalesSlips.AsNoTracking().Include(s => s.Lines)
            .Where(s => s.InvoiceId == id)
            .OrderBy(s => s.SalesDate).ThenBy(s => s.SlipNumber)
            .ToListAsync(ct);
        var receipts = await db.Receipts.AsNoTracking().Include(r => r.Lines)
            .Where(r => r.InvoiceId == id)
            .OrderBy(r => r.ReceiptDate).ThenBy(r => r.ReceiptNumber)
            .ToListAsync(ct);

        // 締めた時点の内容を印字する。保存していない請求書（この機能より前の締め）は、今のマスタを使う。
        var print = PrintSnapshot.Parse(invoice.PrintSnapshot)
            ?? await prints.ForInvoiceAsync(invoice.CustomerId, invoice.CreatedBy, slips, ct)
            ?? throw new DomainException("先に会社の情報を登録してください。");

        return new InvoiceModel(
            invoice.InvoiceNumber, invoice.ClosingDate, invoice.PeriodFrom, invoice.DueDate,
            print.CustomerCode, print.CustomerName, print.Honorific, print.CustomerPostalCode, print.CustomerAddress,
            print.Issuer, print.BankAccount, print.StaffName,
            invoice.PreviousAmount, invoice.ReceiptAmount, invoice.CarriedOver, invoice.SalesAmount, invoice.TaxAmount,
            invoice.BilledAmount,
            slips.Select(s => new InvoiceModelSlip(
                s.SlipNumber, s.SalesDate!.Value, s.CustomerId == invoice.CustomerId ? null : print.CustomerNames.GetValueOrDefault(s.CustomerId),
                s.Lines.OrderBy(l => l.LineNo)
                    .Select(l => ReportLines.From(l, string.Empty))
                    .ToList())).ToList(),
            MigrationReceiptRows(invoice).Concat(receipts.SelectMany(r => r.Lines.OrderBy(l => l.LineNo).Select(l => ReceiptRow(r, l)))).ToList(),
            invoice.Taxes.OrderByDescending(t => t.TaxRate).ThenBy(t => t.TaxCategory)
                .Select(t => new DeliveryNoteTax(new TaxRate(t.TaxCategory, t.TaxRate).Label, t.AmountExcludingTax, t.TaxAmount, t.TaxCategory.IsTaxable()))
                .ToList(),
            invoice.TaxBasis,
            new DeliveryNoteSeals(
                await SealAsync(print.CompanySealImageId, ct), print.StaffBox, await SealAsync(print.StaffSealImageId, ct)),
            invoice is { MigrationFrom: { } from, MigrationTo: { } to } && invoice.MigrationSales != 0
                ? new InvoiceModelMigration(from, to, invoice.MigrationSales)
                : null);
    }

    /// <summary>
    /// 入金の明細を、請求書の行にする。
    /// 貸倒れは、得意先に渡す書類に「御入金」「貸倒れ」と書かず、「調整」として載せる（繰越額には反映する）。
    /// </summary>
    /// <param name="receipt">入金。</param>
    /// <param name="line">入金の明細。</param>
    /// <returns>請求書の行。</returns>
    private static InvoiceModelReceipt ReceiptRow(Receipt receipt, ReceiptLine line)
    {
        var cancelled = line.Amount < 0 && receipt.ReversalOfId is not null ? "の取消" : string.Empty;
        if (line.Behavior == LineBehavior.BadDebt)
        {
            return new InvoiceModelReceipt(receipt.ReceiptDate, "調整" + cancelled, line.Amount, IsAdjustment: true);
        }

        var name = line.TaxCategory is { } category
            ? $"{line.CategoryName}（{TaxRateTable.Get(category, line.OccurredOn ?? receipt.ReceiptDate).Label}）"
            : line.CategoryName;
        return new InvoiceModelReceipt(receipt.ReceiptDate, name + cancelled, line.Amount);
    }

    /// <summary>移行前の入金を、請求書の入金の行にする。</summary>
    /// <param name="invoice">請求書。</param>
    /// <returns>移行前の入金がなければ空。</returns>
    private static IEnumerable<InvoiceModelReceipt> MigrationReceiptRows(Invoice invoice)
        => invoice is { MigrationFrom: { } from, MigrationTo: { } to } && invoice.MigrationReceipts != 0
            ? [new InvoiceModelReceipt(to, $"移行前の入金（{from:M/d}～{to:M/d}）", invoice.MigrationReceipts)]
            : [];

    /// <summary>明細と仕訳を含めて請求書を読み込む。</summary>
    /// <param name="id">請求書の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>請求書。</returns>
    private async Task<Invoice> FindAsync(int id, CancellationToken ct)
        => await db.Invoices.AsNoTracking()
            .Include(i => i.Taxes)
            .Include(i => i.JournalEntry!).ThenInclude(j => j.Lines)
            .Include(i => i.CancelJournalEntry!).ThenInclude(j => j.Lines)
            .SingleOrDefaultAsync(i => i.Id == id, ct)
            ?? throw NotFoundException.For<Invoice>(id);

    /// <summary>印影の画像を読み込む。</summary>
    /// <param name="imageId">画像の Id（なければ null）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画像のバイト列（なければ null）。</returns>
    private async Task<byte[]?> SealAsync(int? imageId, CancellationToken ct)
        => imageId is null
            ? null
            : await db.SealImages.AsNoTracking().Where(i => i.Id == imageId).Select(i => i.Content).FirstOrDefaultAsync(ct);
}
