using System.ComponentModel.DataAnnotations;
using System.Globalization;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Lookup;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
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

/// <summary>得意先の開始残高の登録（画面と CSV の取り込み）と取消。</summary>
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
        var balance = await AddAsync(customer, input, await AccountsAsync(ct), ct);
        await SaveNewAsync(ct);
        return balance.Id;
    }

    /// <summary>
    /// 取り込み用の雛形を作る。開始残高を登録できる請求先を並べ、切替日と、締日から求めた基準日を入れておく。
    /// </summary>
    /// <param name="cutoverDate">切替日（月末）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>CSV ファイルの中身。</returns>
    public async Task<byte[]> TemplateAsync(DateOnly cutoverDate, CancellationToken ct = default)
    {
        OpeningBalance.EnsureCutoverDate(cutoverDate);

        var customers = await db.Customers.AsNoTracking()
            .Where(c => c.BillingCustomerId == null && c.SettlementType == SettlementType.Credit
                && !db.OpeningBalances.Any(o => o.CustomerId == c.Id && o.Status == OpeningBalanceStatus.Active)
                && !db.Invoices.Any(i => i.CustomerId == c.Id && i.Status == InvoiceStatus.Issued))
            .OrderBy(c => c.Code)
            .ToListAsync(ct);

        var rows = customers.Select(c =>
        {
            var schedule = c.ClosingSchedule;
            // 基準日は、切替日と同じ月の最後の締日。都度締めは切替日。
            var closingDate = schedule.Type == ClosingType.PerTransaction
                ? cutoverDate
                : schedule.Days.Max(d => d.ClosingDateOf(cutoverDate.Year, cutoverDate.Month));
            return (IEnumerable<string>)
            [
                Csv.Text(c.Code), Csv.Text(c.Name), schedule.Label,
                closingDate.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture),
                cutoverDate.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture),
                string.Empty, string.Empty, string.Empty,
            ];
        });
        return Csv.Write(rows.Prepend(OpeningBalanceCsv.Header));
    }

    /// <summary>
    /// CSV の開始残高をまとめて登録する。すべての行を確かめ、誤りが1行でもあれば1件も登録しない。
    /// </summary>
    /// <param name="content">CSV ファイルの中身。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>取り込みの結果。</returns>
    public async Task<OpeningBalanceImportResult> ImportAsync(byte[] content, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        var rows = ReadRows(content);
        var accounts = await AccountsAsync(ct);
        var errors = new List<OpeningBalanceImportError>();
        var codes = new HashSet<string>(StringComparer.Ordinal);
        var created = 0;
        var skipped = 0;

        for (var i = 1; i < rows.Count; i++)
        {
            var values = rows[i];
            // Excel で行を消すと、区切りだけの行が残ることがある。
            if (values.All(string.IsNullOrWhiteSpace))
            {
                continue;
            }

            string Field(int index) => index < values.Count ? values[index] : string.Empty;
            var code = MasterLookupService.NormalizeCode(Field(0)).TrimStart('\'');
            try
            {
                // 桁区切りのカンマが引用符で囲まれていないと、列がずれて違う金額になる。
                if (values.Count < OpeningBalanceCsv.Header.Count || values.Count > rows[0].Count
                    || values.Skip(OpeningBalanceCsv.Header.Count).Any(v => !string.IsNullOrWhiteSpace(v)))
                {
                    throw new DomainException("列の数が見出しと違います。金額の桁区切りのカンマがある場合は、取り除いてください。");
                }

                if (!OpeningBalanceCsv.TryParseAmount(Field(5), out var billing)
                    || !OpeningBalanceCsv.TryParseAmount(Field(6), out var received)
                    || !OpeningBalanceCsv.TryParseAmount(Field(7), out var monthEnd))
                {
                    throw new DomainException("金額は数値で入力してください。");
                }

                // 残高がない請求先（雛形のまま、または0）は飛ばす。
                if ((billing ?? 0) == 0 && (received ?? 0) == 0 && (monthEnd ?? 0) == 0)
                {
                    skipped++;
                    continue;
                }

                if (!codes.Add(code))
                {
                    throw new DomainException("同じ請求先の行が、ファイルの中に2つあります。");
                }

                var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Code == code, ct)
                    ?? throw new DomainException("このコードの得意先はありません（Excel で先頭の0が消えていないか確認してください）。");
                var input = new OpeningBalanceInput
                {
                    CustomerId = customer.Id,
                    ClosingDate = OpeningBalanceCsv.ParseDate(Field(3))
                        ?? throw new DomainException("基準日は 2026/12/20 の形で入力してください。"),
                    CutoverDate = OpeningBalanceCsv.ParseDate(Field(4))
                        ?? throw new DomainException("切替日は 2026/12/31 の形で入力してください。"),
                    BillingBalance = billing ?? throw new DomainException("請求残高を入力してください。"),
                    ReceivedAfterClosing = received,
                    MonthEndBalance = monthEnd ?? throw new DomainException("月末残高を入力してください。"),
                };
                await AddAsync(customer, input, accounts, ct);
                created++;
            }
            catch (DomainException ex)
            {
                errors.Add(new OpeningBalanceImportError(i + 1, code, ex.Message));
            }
        }

        if (errors.Count > 0)
        {
            // 保存しないので、途中まで追加した分も登録されない。
            return new OpeningBalanceImportResult(0, skipped, errors);
        }

        if (created == 0)
        {
            throw new DomainException("取り込む行がありません。残高を入力してください。");
        }

        await SaveNewAsync(ct);
        return new OpeningBalanceImportResult(created, skipped, errors);
    }

    /// <summary>CSV を行に分けて、ファイル全体の形式を確かめる。</summary>
    /// <param name="content">CSV ファイルの中身。</param>
    /// <returns>見出しを含む行の一覧。</returns>
    private static IReadOnlyList<IReadOnlyList<string>> ReadRows(byte[] content)
    {
        if (content.Length == 0)
        {
            throw new DomainException("取り込む CSV ファイルを選んでください。");
        }

        if (content.Length > OpeningBalanceCsv.MaxBytes)
        {
            throw new DomainException("ファイルが大きすぎます（1MB まで）。");
        }

        var rows = Csv.Parse(Csv.Decode(content));
        // Excel で右の列に触れてから保存すると、見出しの後ろに空の列が付く。
        var header = rows.Count == 0
            ? []
            : rows[0].Select(v => v.Trim()).Reverse().SkipWhile(v => v.Length == 0).Reverse();
        if (!header.SequenceEqual(OpeningBalanceCsv.Header))
        {
            throw new DomainException($"1行目の見出しが違います。雛形の見出し（{string.Join(",", OpeningBalanceCsv.Header)}）のまま取り込んでください。");
        }

        if (rows.Count - 1 > OpeningBalanceCsv.MaxRows)
        {
            throw new DomainException($"行が多すぎます（{OpeningBalanceCsv.MaxRows:N0}行まで）。ファイルを分けてください。");
        }

        return rows;
    }

    /// <summary>仕訳で使う勘定科目の Id を読み込む。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>勘定科目コードと Id。</returns>
    private async Task<Dictionary<string, int>> AccountsAsync(CancellationToken ct)
        => await db.Accounts.AsNoTracking()
            .Where(a => a.Code == SystemAccountCodes.AccountsReceivable || a.Code == SystemAccountCodes.OpeningBalance)
            .ToDictionaryAsync(a => a.Code, a => a.Id, ct);

    /// <summary>開始残高を確かめて追加する（保存はしない）。画面の登録と CSV の取り込みで、同じ規則を使う。</summary>
    /// <param name="customer">請求先。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="accounts">仕訳で使う勘定科目。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>追加した開始残高。</returns>
    private async Task<OpeningBalance> AddAsync(
        Customer customer, OpeningBalanceInput input, Dictionary<string, int> accounts, CancellationToken ct)
    {
        if (customer.BillingCustomerId is not null)
        {
            throw new DomainException($"「{customer.Name}」には請求先があります。開始残高は請求先に登録してください。");
        }

        if (customer.SettlementType == SettlementType.Cash)
        {
            throw new DomainException($"「{customer.Name}」は現金の得意先なので、売掛金の開始残高は登録できません。");
        }

        var closingDate = input.ClosingDate ?? throw new DomainException("基準日を入力してください。");
        var cutoverDate = input.CutoverDate ?? throw new DomainException("切替日を入力してください。");
        await EnsureNoTransactionsAsync(customer.Id, customer.Name, cutoverDate, ct);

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
        return balance;
    }

    /// <summary>追加した開始残高を保存し、二重の登録を分かるエラーにする。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task SaveNewAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException?.Message.Contains("IX_OpeningBalances_CustomerId", StringComparison.Ordinal) == true)
        {
            throw new DomainException("開始残高を、他のユーザーが先に登録しました。一覧を確認してください。");
        }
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
