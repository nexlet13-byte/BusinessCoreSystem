using System.ComponentModel.DataAnnotations;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Accounting;
using BusinessCore.Application.Common;
using BusinessCore.Application.Lookup;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Billing;

public sealed class ReceiptInput
{
    [Display(Name = "請求先")]
    [Required(ErrorMessage = "{0}を選択してください。")]
    public int? CustomerId { get; set; }

    [Display(Name = "入金日")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [DataType(DataType.Date)]
    public DateOnly? ReceiptDate { get; set; }

    [Display(Name = "回収方法")]
    [EnumDataType(typeof(ReceiptMethod))]
    public ReceiptMethod Method { get; set; } = ReceiptMethod.Transfer;

    [Display(Name = "受取金額")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [Range(typeof(decimal), "0", "999999999999", ErrorMessage = "{0}は{1}〜{2}で入力してください。")]
    public decimal? Amount { get; set; }

    [Display(Name = "振込手数料（当社負担）")]
    [Range(typeof(decimal), "0", "999999", ErrorMessage = "{0}は{1}〜{2}で入力してください。")]
    public decimal? Fee { get; set; }

    [Display(Name = "備考")]
    [StringLength(200, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? Note { get; set; }
}

public sealed record ReceiptListItem(
    int Id, string ReceiptNumber, DateOnly ReceiptDate, string CustomerCode, string CustomerName, ReceiptMethod Method,
    decimal Amount, decimal Fee, string? InvoiceNumber, bool IsReversed, bool IsReversal);

public sealed record ReceiptDetail(
    Receipt Receipt, string CustomerCode, string CustomerName, string? InvoiceNumber, JournalView? Journal, string RowVersion);

/// <summary>入金の登録と取消。仕訳を自動で作る。</summary>
public sealed class ReceiptService(IAppDbContext db, IDocumentNumberGenerator numbers, JournalService journals)
{
    public Task<PagedResult<ReceiptListItem>> SearchAsync(
        string? customerCode, DateOnly? from, DateOnly? to, int page, CancellationToken ct = default)
    {
        var query =
            from r in db.Receipts.AsNoTracking()
            join c in db.Customers on r.CustomerId equals c.Id
            select new { Receipt = r, Customer = c };

        var code = MasterLookupService.NormalizeCode(customerCode);
        if (code.Length > 0)
        {
            query = query.Where(x => x.Customer.Code == code);
        }

        if (from is { } f)
        {
            query = query.Where(x => x.Receipt.ReceiptDate >= f);
        }

        if (to is { } t)
        {
            query = query.Where(x => x.Receipt.ReceiptDate <= t);
        }

        return query
            .OrderByDescending(x => x.Receipt.ReceiptNumber)
            .Select(x => new ReceiptListItem(
                x.Receipt.Id, x.Receipt.ReceiptNumber, x.Receipt.ReceiptDate, x.Customer.Code, x.Customer.Name, x.Receipt.Method,
                x.Receipt.Amount, x.Receipt.Fee,
                db.Invoices.Where(i => i.Id == x.Receipt.InvoiceId).Select(i => i.InvoiceNumber).FirstOrDefault(),
                x.Receipt.IsReversed, x.Receipt.ReversalOfId != null))
            .ToPagedResultAsync(page, cancellationToken: ct);
    }

    public async Task<int> CreateAsync(ReceiptInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == input.CustomerId, ct)
            ?? throw new DomainException("請求先を選択してください。");
        if (customer.BillingCustomerId is not null)
        {
            throw new DomainException($"「{customer.Name}」には請求先があります。入金は請求先に登録してください。");
        }

        var date = input.ReceiptDate ?? throw new DomainException("入金日を入力してください。");
        string[] codes =
        [
            SystemAccountCodes.Cash, SystemAccountCodes.OrdinaryDeposit, SystemAccountCodes.NotesReceivable,
            SystemAccountCodes.ElectronicallyRecordedReceivables, SystemAccountCodes.BankCharges, SystemAccountCodes.AccountsReceivable,
        ];
        var accounts = await db.Accounts.AsNoTracking().Where(a => codes.Contains(a.Code)).ToDictionaryAsync(a => a.Code, a => a.Id, ct);
        var journalNumber = await numbers.NextAsync(DocumentType.Journal, ct);

        var receipt = Receipt.Register(
            await numbers.NextAsync(DocumentType.Receipt, ct), customer.Id, date, input.Method,
            input.Amount ?? 0, input.Fee ?? 0, input.Note,
            r => JournalEntry.Create(
                journalNumber, date, $"入金 {r.ReceiptNumber}",
                [
                    JournalLine.OfDebit(accounts[DebitAccount(r.Method)], r.Amount),
                    JournalLine.OfDebit(accounts[SystemAccountCodes.BankCharges], r.Fee),
                    JournalLine.OfCredit(accounts[SystemAccountCodes.AccountsReceivable], r.Total, r.CustomerId),
                ]));

        db.Receipts.Add(receipt);
        await db.SaveChangesAsync(ct);
        return receipt.Id;
    }

    /// <summary>入金を取り消す。戻り値は取消伝票の Id。</summary>
    public async Task<int> ReverseAsync(int id, DateOnly date, string rowVersion, CancellationToken ct = default)
    {
        var receipt = await FindAsync(db.Receipts, id, ct);
        var number = await numbers.NextAsync(DocumentType.Receipt, ct);
        var journalNumber = await numbers.NextAsync(DocumentType.Journal, ct);

        var red = receipt.Reverse(number, date, j => j.Reverse(journalNumber, date, $"入金の取消 {number}（元 {receipt.ReceiptNumber}）"));

        db.Receipts.Add(red);
        if (!string.IsNullOrEmpty(rowVersion))
        {
            db.SetOriginalRowVersion(receipt, Convert.FromBase64String(rowVersion));
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyException("他のユーザーが先に更新しました。画面を開き直してから、もう一度操作してください。", ex);
        }

        return red.Id;
    }

    public async Task<ReceiptDetail> GetDetailAsync(int id, CancellationToken ct = default)
    {
        var receipt = await FindAsync(db.Receipts.AsNoTracking(), id, ct);
        var customer = await db.Customers.AsNoTracking().SingleAsync(c => c.Id == receipt.CustomerId, ct);
        var invoiceNumber = await db.Invoices.Where(i => i.Id == receipt.InvoiceId).Select(i => i.InvoiceNumber).FirstOrDefaultAsync(ct);
        var journal = receipt.JournalEntry is null ? null : (await journals.ToViewsAsync([receipt.JournalEntry], ct))[0];
        return new ReceiptDetail(receipt, customer.Code, customer.Name, invoiceNumber, journal, Convert.ToBase64String(receipt.RowVersion));
    }

    private static string DebitAccount(ReceiptMethod method) => method switch
    {
        ReceiptMethod.Cash => SystemAccountCodes.Cash,
        ReceiptMethod.Note => SystemAccountCodes.NotesReceivable,
        ReceiptMethod.ElectronicRecord => SystemAccountCodes.ElectronicallyRecordedReceivables,
        _ => SystemAccountCodes.OrdinaryDeposit,
    };

    private static async Task<Receipt> FindAsync(IQueryable<Receipt> query, int id, CancellationToken ct)
        => await query.Include(r => r.JournalEntry!).ThenInclude(j => j.Lines).SingleOrDefaultAsync(r => r.Id == id, ct)
            ?? throw NotFoundException.For<Receipt>(id);
}
