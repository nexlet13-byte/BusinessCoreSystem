using System.ComponentModel.DataAnnotations;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Billing;

/// <summary>開始残高の入力内容。</summary>
public sealed class OpeningBalanceInput
{
    /// <summary>金額の入力欄の上限。</summary>
    private const string Max = "999999999999";

    /// <summary>請求先。</summary>
    [Display(Name = "請求先")]
    public int CustomerId { get; set; }

    /// <summary>基準日。</summary>
    [Display(Name = "基準日（最後の締日）")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [DataType(DataType.Date)]
    public DateOnly? ClosingDate { get; set; }

    /// <summary>切替日。</summary>
    [Display(Name = "切替日（月末）")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [DataType(DataType.Date)]
    public DateOnly? CutoverDate { get; set; }

    /// <summary>請求残高。</summary>
    [Display(Name = "請求残高")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [Range(typeof(decimal), "-" + Max, Max, ErrorMessage = "{0}が大きすぎます。")]
    public decimal? BillingBalance { get; set; }

    /// <summary>基準日の翌日から切替日までの入金。</summary>
    [Display(Name = "締日後の入金")]
    [Range(typeof(decimal), "0", Max, ErrorMessage = "{0}は0以上の金額を入力してください。")]
    public decimal? ReceivedAfterClosing { get; set; }

    /// <summary>月末残高。</summary>
    [Display(Name = "月末残高")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [Range(typeof(decimal), "-" + Max, Max, ErrorMessage = "{0}が大きすぎます。")]
    public decimal? MonthEndBalance { get; set; }
}

/// <summary>開始残高の一覧の1行。</summary>
/// <param name="Id">開始残高の Id。</param>
/// <param name="CustomerCode">請求先コード。</param>
/// <param name="CustomerName">請求先名。</param>
/// <param name="ClosingDate">基準日。</param>
/// <param name="CutoverDate">切替日。</param>
/// <param name="BillingBalance">請求残高。</param>
/// <param name="ReceivedAfterClosing">締日後の入金。</param>
/// <param name="MonthEndBalance">月末残高。</param>
/// <param name="Status">状態。</param>
/// <param name="IsBilled">請求締めに使ったか（使った後は取り消せない）。</param>
/// <param name="RowVersion">行バージョン。</param>
public sealed record OpeningBalanceListItem(
    int Id, string CustomerCode, string CustomerName, DateOnly ClosingDate, DateOnly CutoverDate,
    decimal BillingBalance, decimal ReceivedAfterClosing, decimal MonthEndBalance, OpeningBalanceStatus Status,
    bool IsBilled, string RowVersion);

/// <summary>得意先の開始残高の登録と取消。</summary>
/// <param name="db">データベース。</param>
/// <param name="numbers">伝票番号の採番。</param>
public sealed class OpeningBalanceService(IAppDbContext db, IDocumentNumberGenerator numbers)
{
    /// <summary>開始残高の一覧を、請求先コード順で返す。</summary>
    /// <param name="page">ページ番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧の1ページ分。</returns>
    public async Task<PagedResult<OpeningBalanceListItem>> SearchAsync(int page, CancellationToken ct = default)
    {
        var query = from balance in db.OpeningBalances.AsNoTracking()
                    join customer in db.Customers on balance.CustomerId equals customer.Id
                    select new
                    {
                        Balance = balance,
                        customer.Code,
                        customer.Name,
                        IsBilled = db.Invoices.Any(i => i.CustomerId == balance.CustomerId && i.Status == InvoiceStatus.Issued),
                    };

        var result = await query
            .OrderBy(x => x.Code).ThenBy(x => x.Balance.Id)
            .ToPagedResultAsync(page, cancellationToken: ct);
        var items = result.Items
            .Select(x => new OpeningBalanceListItem(
                x.Balance.Id, x.Code, x.Name, x.Balance.ClosingDate, x.Balance.CutoverDate,
                x.Balance.BillingBalance, x.Balance.ReceivedAfterClosing, x.Balance.MonthEndBalance, x.Balance.Status,
                x.Balance.Status == OpeningBalanceStatus.Active && x.IsBilled, Convert.ToBase64String(x.Balance.RowVersion)))
            .ToList();
        return new PagedResult<OpeningBalanceListItem>(items, result.Page, result.PageSize, result.TotalCount);
    }

    /// <summary>開始残高を登録して、月末残高の仕訳を作る。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>登録した開始残高の Id。</returns>
    public async Task<int> CreateAsync(OpeningBalanceInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == input.CustomerId, ct)
            ?? throw new DomainException("請求先を選択してください。");
        if (customer.BillingCustomerId is not null)
        {
            throw new DomainException($"「{customer.Name}」には請求先があります。開始残高は請求先に登録してください。");
        }

        var closingDate = input.ClosingDate ?? throw new DomainException("基準日を入力してください。");
        var cutoverDate = input.CutoverDate ?? throw new DomainException("切替日を入力してください。");
        await EnsureNoTransactionsAsync(customer.Id, customer.Name, cutoverDate, ct);

        var accounts = await db.Accounts.AsNoTracking()
            .Where(a => a.Code == SystemAccountCodes.AccountsReceivable || a.Code == SystemAccountCodes.OpeningBalance)
            .ToDictionaryAsync(a => a.Code, a => a.Id, ct);
        var journalNumber = input.MonthEndBalance is not (null or 0)
            ? await numbers.NextAsync(DocumentType.Journal, ct)
            : string.Empty;

        var balance = OpeningBalance.Register(
            customer.Id, closingDate, cutoverDate,
            input.BillingBalance ?? 0, input.ReceivedAfterClosing ?? 0, input.MonthEndBalance ?? 0,
            amount => JournalEntry.Create(
                journalNumber, cutoverDate, $"開始残高 {customer.Name}",
                [
                    JournalLine.OfDebit(accounts[SystemAccountCodes.AccountsReceivable], amount, customer.Id),
                    JournalLine.OfCredit(accounts[SystemAccountCodes.OpeningBalance], amount),
                ]));

        db.OpeningBalances.Add(balance);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException?.Message.Contains("IX_OpeningBalances_CustomerId", StringComparison.Ordinal) == true)
        {
            throw new DomainException("この請求先の開始残高は、他のユーザーが先に登録しました。一覧を確認してください。");
        }

        return balance.Id;
    }

    /// <summary>開始残高を取り消す。請求締めに使った後は取り消せない。</summary>
    /// <param name="id">開始残高の Id。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task CancelAsync(int id, string rowVersion, CancellationToken ct = default)
    {
        var balance = await db.OpeningBalances
            .Include(o => o.JournalEntry!).ThenInclude(j => j.Lines)
            .SingleOrDefaultAsync(o => o.Id == id, ct)
            ?? throw NotFoundException.For<OpeningBalance>(id);
        if (await db.Invoices.AnyAsync(i => i.CustomerId == balance.CustomerId && i.Status == InvoiceStatus.Issued, ct))
        {
            throw new DomainException("この請求先は締めた請求書があります。先に締めを取り消してください。");
        }

        var journalNumber = balance.JournalEntry is null ? string.Empty : await numbers.NextAsync(DocumentType.Journal, ct);
        balance.Cancel(j => j.Reverse(journalNumber, balance.CutoverDate, $"開始残高の取消（元 {j.EntryNumber}）"));
        db.SetOriginalRowVersion(balance, rowVersion);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyException("他のユーザーが先に更新しました。画面を開き直してから、もう一度操作してください。", ex);
        }
    }

    /// <summary>開始残高と二重になる登録や取引がないことを確認する。</summary>
    /// <param name="customerId">請求先の Id。</param>
    /// <param name="name">請求先の名称（エラーの表示用）。</param>
    /// <param name="cutoverDate">切替日。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task EnsureNoTransactionsAsync(int customerId, string name, DateOnly cutoverDate, CancellationToken ct)
    {
        if (await db.OpeningBalances.AnyAsync(o => o.CustomerId == customerId && o.Status == OpeningBalanceStatus.Active, ct))
        {
            throw new DomainException($"「{name}」の開始残高は登録済みです。直すには、先に取り消してください。");
        }

        if (await db.Invoices.AnyAsync(i => i.CustomerId == customerId && i.Status == InvoiceStatus.Issued, ct))
        {
            throw new DomainException($"「{name}」には締めた請求書があるため、開始残高は登録できません。");
        }

        // 切替日より後の取引は、開始残高と重ならないので、先に入力していてもよい。
        var receivable = await (
            from entry in db.JournalEntries
            from line in entry.Lines
            join account in db.Accounts on line.AccountId equals account.Id
            where account.Code == SystemAccountCodes.AccountsReceivable && line.CustomerId == customerId && entry.EntryDate <= cutoverDate
            select line.Debit - line.Credit).SumAsync(ct);
        if (receivable != 0
            || await db.SalesSlips.AnyAsync(s => s.BillingCustomerId == customerId && s.SalesDate != null && s.SalesDate <= cutoverDate, ct)
            || await db.Receipts.AnyAsync(r => r.CustomerId == customerId && r.ReceiptDate <= cutoverDate, ct))
        {
            throw new DomainException($"「{name}」には {cutoverDate:yyyy/MM/dd} 以前の取引があるため、開始残高は登録できません。");
        }
    }
}
