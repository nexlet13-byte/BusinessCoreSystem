using System.ComponentModel.DataAnnotations;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Accounting;
using BusinessCore.Application.Common;
using BusinessCore.Application.Lookup;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Tax;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Billing;

public sealed class ReceiptInput
{
    /// <summary>登録画面ごとの送信番号。同じ番号の2回目の送信は、二重に登録しない。</summary>
    public Guid? SubmissionToken { get; set; }

    [Display(Name = "請求先")]
    [Required(ErrorMessage = "{0}を選択してください。")]
    public int? CustomerId { get; set; }

    [Display(Name = "入金日")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [DataType(DataType.Date)]
    public DateOnly? ReceiptDate { get; set; }

    [Display(Name = "備考")]
    [StringLength(200, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? Note { get; set; }

    public List<ReceiptLineInput> Lines { get; set; } = [];
}

public sealed class ReceiptLineInput
{
    [Display(Name = "区分")]
    public int? LineCategoryId { get; set; }

    [Display(Name = "金額")]
    [Range(typeof(decimal), "-999999999999", "999999999999", ErrorMessage = "{0}は{1}〜{2}で入力してください。")]
    public decimal? Amount { get; set; }

    [Display(Name = "税区分")]
    public TaxCategory TaxCategory { get; set; } = TaxCategory.Standard;

    [Display(Name = "摘要")]
    [StringLength(100, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? Note { get; set; }
}

public sealed record ReceiptListItem(
    int Id, string ReceiptNumber, DateOnly ReceiptDate, string CustomerCode, string CustomerName, string Categories,
    decimal Total, string? InvoiceNumber, bool IsReversed, bool IsReversal);

public sealed record ReceiptDetail(
    Receipt Receipt, string CustomerCode, string CustomerName, string? InvoiceNumber, JournalView? Journal, string RowVersion);

/// <summary>入金の登録と取消。仕訳を自動で作る。</summary>
public sealed class ReceiptService(IAppDbContext db, IDocumentNumberGenerator numbers, JournalService journals, SubmissionGuard submissions)
{
    public async Task<PagedResult<ReceiptListItem>> SearchAsync(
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

        var result = await query
            .OrderByDescending(x => x.Receipt.ReceiptNumber)
            .Select(x => new
            {
                x.Receipt.Id, x.Receipt.ReceiptNumber, x.Receipt.ReceiptDate, x.Customer.Code, x.Customer.Name,
                Categories = x.Receipt.Lines.OrderBy(l => l.LineNo).Select(l => l.CategoryName).ToList(),
                x.Receipt.Total,
                InvoiceNumber = db.Invoices.Where(i => i.Id == x.Receipt.InvoiceId).Select(i => i.InvoiceNumber).FirstOrDefault(),
                x.Receipt.IsReversed,
                IsReversal = x.Receipt.ReversalOfId != null,
            })
            .ToPagedResultAsync(page, cancellationToken: ct);

        var items = result.Items
            .Select(x => new ReceiptListItem(
                x.Id, x.ReceiptNumber, x.ReceiptDate, x.Code, x.Name, string.Join("・", x.Categories.Distinct()), x.Total,
                x.InvoiceNumber, x.IsReversed, x.IsReversal))
            .ToList();
        return new PagedResult<ReceiptListItem>(items, result.Page, result.PageSize, result.TotalCount);
    }

    /// <summary>入金で選べる区分（コード順）。</summary>
    public async Task<IReadOnlyList<LineCategory>> CategoriesAsync(CancellationToken ct = default)
        => await db.LineCategories.AsNoTracking()
            .Where(c => c.SlipKind == SlipKind.Receipt && c.IsActive)
            .OrderBy(c => c.Code)
            .ToListAsync(ct);

    public async Task<int> CreateAsync(ReceiptInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (await submissions.FindAsync(input.SubmissionToken, SubmissionKind.Receipt, ct) is { } existing)
        {
            return existing;
        }

        var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == input.CustomerId, ct)
            ?? throw new DomainException("請求先を選択してください。");
        // 無効にした得意先でも、残っている請求の入金は登録できる（取引をやめても、支払いは続くため）。
        // 後から請求先を付けた得意先でも、それまでの残高が残っている間は、その得意先に入金を登録できる。
        if (customer.BillingCustomerId is not null && !await BillingCustomers.IsBillingCustomerAsync(db, customer.Id, ct))
        {
            throw new DomainException($"「{customer.Name}」には請求先があります。入金は請求先に登録してください。");
        }

        var date = input.ReceiptDate ?? throw new DomainException("入金日を入力してください。");
        var categories = await CategoriesAsync(ct);
        var specs = input.Lines
            .Select((line, index) =>
            {
                var category = categories.FirstOrDefault(c => c.Id == line.LineCategoryId)
                    ?? throw new DomainException($"{index + 1}行目：区分を選択してください。");
                return new ReceiptLineSpec(category.Behavior, category.Name, line.Amount ?? 0, line.TaxCategory, line.Note);
            })
            .ToList();

        var accounts = await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Code, a => a.Id, ct);
        var journalNumber = await numbers.NextAsync(DocumentType.Journal, ct);

        var receipt = Receipt.Register(
            await numbers.NextAsync(DocumentType.Receipt, ct), customer.Id, date, specs, input.Note,
            r => JournalEntry.Create(journalNumber, date, $"入金 {r.ReceiptNumber}", JournalLines(r, accounts)));

        db.Receipts.Add(receipt);
        submissions.Record(input.SubmissionToken, SubmissionKind.Receipt, receipt.ReceiptNumber);
        return await submissions.SaveAsync(
            () => db.SaveChangesAsync(ct), input.SubmissionToken, SubmissionKind.Receipt, () => receipt.Id, ct);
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

    /// <summary>
    /// 入金の仕訳。借方は明細の区分ごとの科目、貸方は売掛金。
    /// 値引きと売上割引は、含まれる消費税を仮受消費税の戻しに分ける。多く受け取った入金差額は雑収入にする。
    /// </summary>
    private static List<JournalLine> JournalLines(Receipt receipt, Dictionary<string, int> accounts)
    {
        var lines = new List<JournalLine>();
        foreach (var line in receipt.Lines.OrderBy(l => l.LineNo))
        {
            if (line.Behavior == LineBehavior.Difference && line.Amount < 0)
            {
                lines.Add(JournalLine.OfCredit(accounts[SystemAccountCodes.MiscellaneousIncome], -line.Amount));
                continue;
            }

            lines.Add(JournalLine.OfDebit(accounts[DebitAccount(line.Behavior)], line.Amount - line.TaxAmount));
            lines.Add(JournalLine.OfDebit(accounts[SystemAccountCodes.ProvisionalTaxReceived], line.TaxAmount));
        }

        lines.Add(JournalLine.OfCredit(accounts[SystemAccountCodes.AccountsReceivable], receipt.Total, receipt.CustomerId));
        return lines;
    }

    private static string DebitAccount(LineBehavior behavior) => behavior switch
    {
        // 他人が振り出した小切手は現金。
        LineBehavior.Cash or LineBehavior.Check => SystemAccountCodes.Cash,
        LineBehavior.BankTransfer => SystemAccountCodes.OrdinaryDeposit,
        LineBehavior.PromissoryNote => SystemAccountCodes.NotesReceivable,
        LineBehavior.ElectronicRecord => SystemAccountCodes.ElectronicallyRecordedReceivables,
        LineBehavior.Offset => SystemAccountCodes.AccountsPayable,
        LineBehavior.BankFee => SystemAccountCodes.BankCharges,
        LineBehavior.ReceiptDiscount => SystemAccountCodes.Sales,
        LineBehavior.CashDiscount => SystemAccountCodes.SalesCashDiscount,
        LineBehavior.Difference => SystemAccountCodes.MiscellaneousLoss,
        LineBehavior.AdvanceApplied => SystemAccountCodes.AdvancesReceived,
        _ => throw new ArgumentOutOfRangeException(nameof(behavior), behavior, null),
    };

    private static async Task<Receipt> FindAsync(IQueryable<Receipt> query, int id, CancellationToken ct)
        => await query.Include(r => r.Lines).Include(r => r.JournalEntry!).ThenInclude(j => j.Lines)
            .SingleOrDefaultAsync(r => r.Id == id, ct)
            ?? throw NotFoundException.For<Receipt>(id);
}
