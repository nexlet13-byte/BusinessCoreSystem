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

/// <summary>入金の登録の入力。</summary>
public sealed class ReceiptInput
{
    /// <summary>登録画面ごとの送信番号。同じ番号の2回目の送信は、二重に登録しない。</summary>
    public Guid? SubmissionToken { get; set; }

    /// <summary>請求先の得意先の Id。</summary>
    [Display(Name = "請求先")]
    [Required(ErrorMessage = "{0}を選択してください。")]
    public int? CustomerId { get; set; }

    /// <summary>入金日。</summary>
    [Display(Name = "入金日")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [DataType(DataType.Date)]
    public DateOnly? ReceiptDate { get; set; }

    /// <summary>備考。</summary>
    [Display(Name = "備考")]
    [StringLength(200, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? Note { get; set; }

    /// <summary>入金の明細。</summary>
    public List<ReceiptLineInput> Lines { get; set; } = [];

    /// <summary>未消込の入金を確定するときの、元の未消込の入金の Id（画面専用。API では使わない）。</summary>
    public int? UnmatchedReceiptId { get; set; }

    /// <summary>未消込の入金を確定するとき、振込人名を請求先の振込名義として覚えるか（画面専用）。</summary>
    public bool RememberPayerName { get; set; }
}

/// <summary>入金の明細1行分の入力。</summary>
public sealed class ReceiptLineInput
{
    /// <summary>区分の Id。</summary>
    [Display(Name = "区分")]
    public int? LineCategoryId { get; set; }

    /// <summary>金額。</summary>
    [Display(Name = "金額")]
    [Range(typeof(decimal), "-999999999999", "999999999999", ErrorMessage = "{0}は{1}〜{2}で入力してください。")]
    public decimal? Amount { get; set; }

    /// <summary>税区分（値引き・売上割引・貸倒れ）。</summary>
    [Display(Name = "税区分")]
    public TaxCategory TaxCategory { get; set; } = TaxCategory.Standard;

    /// <summary>振込先の自社の銀行口座（振込のみ）。</summary>
    [Display(Name = "振込先の口座")]
    public int? BankAccountId { get; set; }

    /// <summary>相殺する買掛金の仕入先（相殺のみ）。</summary>
    [Display(Name = "仕入先")]
    public int? SupplierId { get; set; }

    /// <summary>貸倒れにする売掛金の発生日（貸倒れのみ）。</summary>
    [Display(Name = "売掛金の発生日")]
    [DataType(DataType.Date)]
    public DateOnly? OccurredOn { get; set; }

    /// <summary>摘要。</summary>
    [Display(Name = "摘要")]
    [StringLength(100, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? Note { get; set; }
}

/// <summary>入金画面で選べる自社の銀行口座。</summary>
/// <param name="Id">口座の Id。</param>
/// <param name="Label">表示する文字。</param>
public sealed record BankAccountOption(int Id, string Label);

/// <summary>入金画面で、相殺の仕入先に選べる仕入先の選択肢。</summary>
/// <param name="Id">仕入先の Id。</param>
/// <param name="Label">表示名（コードと名称）。</param>
public sealed record SupplierOption(int Id, string Label);

/// <summary>入金一覧の1行。</summary>
/// <param name="Id">主キー。</param>
/// <param name="ReceiptNumber">入金番号。</param>
/// <param name="ReceiptDate">入金日。</param>
/// <param name="CustomerCode">得意先コード。</param>
/// <param name="CustomerName">得意先名。</param>
/// <param name="Categories">区分の名称の一覧。</param>
/// <param name="Total">合計。</param>
/// <param name="InvoiceNumber">載せた請求書の番号。</param>
/// <param name="IsReversed">取り消されたか。</param>
/// <param name="IsReversal">取消の伝票か。</param>
public sealed record ReceiptListItem(
    int Id, string ReceiptNumber, DateOnly ReceiptDate, string CustomerCode, string CustomerName, string Categories,
    decimal Total, string? InvoiceNumber, bool IsReversed, bool IsReversal);

/// <summary>入金の詳細。</summary>
/// <param name="Receipt">入金。</param>
/// <param name="CustomerCode">得意先コード。</param>
/// <param name="CustomerName">得意先名。</param>
/// <param name="InvoiceNumber">載せた請求書の番号。</param>
/// <param name="Journal">仕訳。</param>
/// <param name="RowVersion">行バージョン。</param>
/// <param name="BankAccountLabels">振込先の口座の表示名（口座の Id ごと）。</param>
/// <param name="SupplierLabels">相殺の仕入先の表示名（仕入先の Id ごと）。</param>
public sealed record ReceiptDetail(
    Receipt Receipt, string CustomerCode, string CustomerName, string? InvoiceNumber, JournalView? Journal, string RowVersion,
    IReadOnlyDictionary<int, string> BankAccountLabels, IReadOnlyDictionary<int, string> SupplierLabels);

/// <summary>入金の登録結果（API 用）。</summary>
/// <param name="Id">入金の Id。</param>
/// <param name="ReceiptNumber">入金番号。</param>
/// <param name="AlreadyRegistered">同じ送信番号で、すでに登録されていたか（そのときは、新しい入金は作られていない）。</param>
public sealed record ReceiptRegistration(int Id, string ReceiptNumber, bool AlreadyRegistered);

/// <summary>入金の登録と取消。仕訳を自動で作る。</summary>
/// <param name="db">データベース。</param>
/// <param name="numbers">伝票番号の採番。</param>
/// <param name="journals">仕訳の照会。</param>
/// <param name="submissions">二重登録の防止。</param>
/// <param name="fiscalCalendar">会計期間の照会。</param>
public sealed class ReceiptService(
    IAppDbContext db, IDocumentNumberGenerator numbers, JournalService journals, SubmissionGuard submissions, FiscalCalendar fiscalCalendar)
{
    /// <summary>入金を検索する。</summary>
    /// <param name="customerCode">得意先コード。</param>
    /// <param name="from">入金日の開始。</param>
    /// <param name="to">入金日の終了。</param>
    /// <param name="page">ページ番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧の1ページ分。</returns>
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
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>区分の一覧。</returns>
    public async Task<IReadOnlyList<LineCategory>> CategoriesAsync(CancellationToken ct = default)
        => await db.LineCategories.AsNoTracking()
            .Where(c => c.SlipKind == SlipKind.Receipt && c.IsActive)
            .OrderBy(c => c.Code)
            .ToListAsync(ct);

    /// <summary>入金画面で相殺の仕入先に選べる、有効な仕入先を返す。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>仕入先の選択肢（コード順）。</returns>
    public async Task<IReadOnlyList<SupplierOption>> SupplierOptionsAsync(CancellationToken ct = default)
    {
        var suppliers = await db.Suppliers.AsNoTracking().Where(s => s.IsActive).OrderBy(s => s.Code).Select(s => new { s.Id, s.Code, s.Name }).ToListAsync(ct);
        return suppliers.Select(s => new SupplierOption(s.Id, $"{s.Code} {s.Name}")).ToList();
    }

    /// <summary>入金画面で振込先に選べる、有効な自社の銀行口座を返す。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>口座の選択肢（口座コード順）。</returns>
    public async Task<IReadOnlyList<BankAccountOption>> BankAccountOptionsAsync(CancellationToken ct = default)
    {
        var accounts = await (
            from a in db.BankAccounts.AsNoTracking()
            join b in db.BankBranches.AsNoTracking() on a.BankBranchId equals b.Id
            where a.IsActive
            orderby a.Code
            select new { a.Id, a.Code, b.BankName, b.BranchName, a.DepositType, a.AccountNumber })
            .ToListAsync(ct);
        return accounts.Select(a => new BankAccountOption(a.Id, BankAccountLabel(a.Code, a.BankName, a.BranchName, a.DepositType, a.AccountNumber))).ToList();
    }

    /// <summary>
    /// 入金を登録して、登録した入金の Id と番号を返す（API 用）。同じ送信番号で登録済みなら、新しく登録せず、登録済みの入金を返す。
    /// 登録の内容は <see cref="CreateAsync"/> と同じ。
    /// </summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>登録結果。</returns>
    /// <exception cref="ConcurrencyException">同じ送信番号で、別の内容（請求先・入金日・合計が違う）の入金が登録済みのとき。</exception>
    public async Task<ReceiptRegistration> RegisterAsync(ReceiptInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var (id, already) = await CreateCoreAsync(input, ct);
        var saved = await db.Receipts.AsNoTracking().Where(r => r.Id == id)
            .Select(r => new { r.ReceiptNumber, r.CustomerId, r.ReceiptDate, r.Total }).SingleAsync(ct);
        // 送信番号が重なった（別の入金に同じ番号を付けた、送り側の不具合など）ときに、黙って「登録済み」にして入金を落とさない。
        if (already && (saved.CustomerId != input.CustomerId || saved.ReceiptDate != input.ReceiptDate || saved.Total != input.Lines.Sum(l => l.Amount ?? 0)))
        {
            throw new ConcurrencyException("この送信番号では、別の内容の入金がすでに登録されています。送信番号を見直してください。");
        }

        return new ReceiptRegistration(id, saved.ReceiptNumber, already);
    }

    /// <summary>入金を登録して仕訳を作る。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>登録した入金の Id。</returns>
    public async Task<int> CreateAsync(ReceiptInput input, CancellationToken ct = default)
        => (await CreateCoreAsync(input, ct)).Id;

    /// <summary>入金を登録して仕訳を作る。同じ送信番号で登録済みだったか（同時送信で先に登録されていた場合を含む）も返す。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>入金の Id と、登録済みの入金を返したか。</returns>
    private async Task<(int Id, bool Already)> CreateCoreAsync(ReceiptInput input, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (await submissions.FindAsync(input.SubmissionToken, SubmissionKind.Receipt, ct) is { } existing)
        {
            return (existing, true);
        }

        var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == input.CustomerId, ct)
            ?? throw new DomainException("請求先を選択してください。");
        if (customer.SettlementType == SettlementType.Cash)
        {
            throw new DomainException($"「{customer.Name}」は現金の得意先です。入金は、売上を計上したときに自動で登録されます。");
        }

        // 無効にした得意先でも、残っている請求の入金は登録できる（取引をやめても、支払いは続くため）。
        // 後から請求先を付けた得意先でも、それまでの残高が残っている間は、その得意先に入金を登録できる。
        if (customer.BillingCustomerId is not null && !await BillingCustomers.IsBillingCustomerAsync(db, customer.Id, ct))
        {
            throw new DomainException($"「{customer.Name}」には請求先があります。入金は請求先に登録してください。");
        }

        var date = input.ReceiptDate ?? throw new DomainException("入金日を入力してください。");
        await OpeningBalances.EnsureAfterCutoverAsync(db, [customer.Id], date, ct);
        var categories = await CategoriesAsync(ct);
        var bankAccounts = await db.BankAccounts.AsNoTracking().Where(a => a.IsActive).ToDictionaryAsync(a => a.Id, a => a.DepositType, ct);
        var activeSuppliers = (await db.Suppliers.AsNoTracking().Where(s => s.IsActive).Select(s => s.Id).ToListAsync(ct)).ToHashSet();
        var specs = input.Lines
            .Select((line, index) =>
            {
                var category = categories.FirstOrDefault(c => c.Id == line.LineCategoryId)
                    ?? throw new DomainException($"{index + 1}行目：区分を選択してください。");
                // 発生日は貸倒れだけで使う（ほかの区分に残っていても保存しない）。
                // 口座は振込だけで使う。選べるのは有効な口座だけ。
                if (category.Behavior == LineBehavior.BankTransfer && line.BankAccountId is { } accountId && !bankAccounts.ContainsKey(accountId))
                {
                    throw new DomainException($"{index + 1}行目：選択した口座は使えません。");
                }

                // 相殺の仕入先も同じ。選べるのは有効な仕入先だけ。
                if (category.Behavior == LineBehavior.Offset && line.SupplierId is { } supplierId && !activeSuppliers.Contains(supplierId))
                {
                    throw new DomainException($"{index + 1}行目：選択した仕入先は使えません。");
                }

                return new ReceiptLineSpec(
                    category.Behavior, category.Name, line.Amount ?? 0, line.TaxCategory, line.Note,
                    category.Behavior == LineBehavior.BadDebt ? line.OccurredOn : null,
                    category.Behavior == LineBehavior.BankTransfer ? line.BankAccountId : null,
                    category.Behavior == LineBehavior.Offset ? line.SupplierId : null);
            })
            .ToList();

        var accounts = await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Code, a => a.Id, ct);
        var fiscalYear = await fiscalCalendar.ContainingAsync(date, ct);
        var allowanceBalance = await AllowanceForBadDebtAsync(customer.Id, date, specs, fiscalYear, ct);
        var journalNumber = await numbers.NextAsync(DocumentType.Journal, ct);

        var receipt = Receipt.Register(
            await numbers.NextAsync(DocumentType.Receipt, ct), customer.Id, date, specs, input.Note,
            r => JournalEntry.Create(JournalSourceType.Receipt, journalNumber, date, $"入金 {r.ReceiptNumber}", JournalLines(r, accounts, bankAccounts, allowanceBalance, fiscalYear)));

        db.Receipts.Add(receipt);
        submissions.Record(input.SubmissionToken, SubmissionKind.Receipt, receipt.ReceiptNumber);
        var savedId = await submissions.SaveAsync(
            async () =>
            {
                try
                {
                    await db.SaveChangesAsync(ct);
                }
                catch (DbUpdateConcurrencyException ex)
                {
                    throw new ConcurrencyException("他のユーザーが貸倒引当金を先に更新しました。もう一度、登録してください。", ex);
                }
            },
            input.SubmissionToken, SubmissionKind.Receipt, () => receipt.Id, ct);

        // 保存できていれば、返った Id は自分の入金の Id。違えば、同時に送られた同じ送信番号が先に登録されていた。
        return (savedId, !(receipt.Id > 0 && receipt.Id == savedId));
    }

    /// <summary>
    /// 貸倒れの明細があるとき、確認をして、取り崩せる貸倒引当金の額を返す（貸倒れがなければ 0）。
    /// 貸倒れの合計は、入金日の売掛金の残高（ほかの明細を消し込んだ残り）を超えられない。
    /// 取り崩せる額は、入金日以降のどの日も引当金の残高がマイナスにならない範囲。
    /// 当期に発生した売掛金だけの貸倒れは引当金を使わないので、引当金には触れず 0 を返す。
    /// </summary>
    /// <param name="customerId">請求先の Id。</param>
    /// <param name="date">入金日。</param>
    /// <param name="specs">入金の明細。</param>
    /// <param name="fiscalYear">入金日を含む会計年度（この会計年度に発生した売掛金は、引当金を使わない）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>取り崩せる貸倒引当金の額。</returns>
    private async Task<decimal> AllowanceForBadDebtAsync(
        int customerId, DateOnly date, List<ReceiptLineSpec> specs, FiscalYear fiscalYear, CancellationToken ct)
    {
        var badDebt = specs.Where(s => s.Behavior == LineBehavior.BadDebt).Sum(s => s.Amount);
        if (badDebt == 0)
        {
            return 0m;
        }

        var receivable = await ReceivableLedger.Through(db, date)
            .Where(l => l.CustomerId == customerId).SumAsync(l => l.Amount, ct);
        var others = specs.Where(s => s.Behavior != LineBehavior.BadDebt).Sum(s => s.Amount);
        if (badDebt > receivable - others)
        {
            throw new DomainException(
                $"貸倒れの金額（{badDebt:N0}円）が、{date:yyyy/MM/dd} の売掛金の残高（ほかの明細を消し込んだ残り {Math.Max(receivable - others, 0):N0}円）を超えています。");
        }

        // 当期に発生した売掛金だけの貸倒れは、引当金を使わない（全額が貸倒損失）ので、引当金には触れない。
        if (!specs.Any(s => s.Behavior == LineBehavior.BadDebt && !IsCurrentYear(s.OccurredOn, fiscalYear)))
        {
            return 0m;
        }

        // 同時に貸倒引当金の設定・取消・開始残高や、ほかの貸倒れが登録されたときは、保存させない（最後の設定と有効な開始残高の行バージョンを条件に入れる）。
        await AllowanceBalance.GuardConcurrencyAsync(db, ct);
        return Math.Max(await AllowanceBalance.MinimumFromAsync(db, date, ct), 0m);
    }

    /// <summary>入金を取り消す。戻り値は取消伝票の Id。</summary>
    /// <param name="id">入金の Id。</param>
    /// <param name="date">取消の日付。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>取消伝票の Id。</returns>
    public async Task<int> ReverseAsync(int id, DateOnly date, string rowVersion, CancellationToken ct = default)
    {
        var receipt = await FindAsync(db.Receipts, id, ct);
        if (receipt.SalesSlipId is not null)
        {
            throw new DomainException("現金売りの入金は、単独では取り消せません。売上伝票を赤伝で取り消すか、訂正してください。");
        }

        var number = await numbers.NextAsync(DocumentType.Receipt, ct);
        var journalNumber = await numbers.NextAsync(DocumentType.Journal, ct);

        var red = receipt.Reverse(number, date, j => j.Reverse(journalNumber, date, $"入金の取消 {number}（元 {receipt.ReceiptNumber}）"));

        db.Receipts.Add(red);
        db.SetOriginalRowVersion(receipt, rowVersion);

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

    /// <summary>入金の詳細を返す。</summary>
    /// <param name="id">入金の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>詳細。</returns>
    public async Task<ReceiptDetail> GetDetailAsync(int id, CancellationToken ct = default)
    {
        var receipt = await FindAsync(db.Receipts.AsNoTracking(), id, ct);
        var customer = await db.Customers.AsNoTracking().SingleAsync(c => c.Id == receipt.CustomerId, ct);
        var invoiceNumber = await db.Invoices.Where(i => i.Id == receipt.InvoiceId).Select(i => i.InvoiceNumber).FirstOrDefaultAsync(ct);
        var journal = receipt.JournalEntry is null ? null : (await journals.ToViewsAsync([receipt.JournalEntry], ct))[0];
        var accountIds = receipt.Lines.Where(l => l.BankAccountId is not null).Select(l => l.BankAccountId!.Value).Distinct().ToList();
        var labels = await BankAccountLabelsAsync(accountIds, ct);
        var supplierIds = receipt.Lines.Where(l => l.SupplierId is not null).Select(l => l.SupplierId!.Value).Distinct().ToList();
        var supplierLabels = (await db.Suppliers.AsNoTracking().Where(s => supplierIds.Contains(s.Id)).Select(s => new { s.Id, s.Code, s.Name }).ToListAsync(ct))
            .ToDictionary(s => s.Id, s => $"{s.Code} {s.Name}");
        return new ReceiptDetail(receipt, customer.Code, customer.Name, invoiceNumber, journal, Convert.ToBase64String(receipt.RowVersion), labels, supplierLabels);
    }

    /// <summary>
    /// 入金の仕訳。借方は明細の区分ごとの科目、貸方は売掛金。
    /// 値引きと売上割引は、含まれる消費税を仮受消費税の戻しに分ける。多く受け取った入金差額は雑収入にする。
    /// 貸倒れは、前期以前に発生した売掛金なら、税抜額を貸倒引当金の残高まで取り崩し、足りない分を貸倒損失にする。
    /// 当期に発生した売掛金（発生日が入金日と同じ会計年度）は、引当金を使わず、税抜額の全額を貸倒損失にする。
    /// </summary>
    /// <param name="receipt">入金。</param>
    /// <param name="accounts">勘定科目コードと Id。</param>
    /// <param name="bankAccounts">自社の銀行口座の Id と預金の種別（振込の科目を決める）。</param>
    /// <param name="allowanceBalance">貸倒れの取崩しに使える貸倒引当金の額。</param>
    /// <param name="fiscalYear">入金日を含む会計年度。</param>
    /// <returns>仕訳の行。</returns>
    private static List<JournalLine> JournalLines(
        Receipt receipt, Dictionary<string, int> accounts, Dictionary<int, DepositType> bankAccounts, decimal allowanceBalance, FiscalYear fiscalYear)
    {
        var lines = new List<JournalLine>();
        var remainingAllowance = Math.Max(allowanceBalance, 0m);
        foreach (var line in receipt.Lines.OrderBy(l => l.LineNo))
        {
            if (line.Behavior == LineBehavior.BadDebt)
            {
                // 貸倒れの税抜額を、引当金の残高まで取り崩す。複数の明細があっても、合計が残高を超えない。
                var excludingTax = line.Amount - line.TaxAmount;
                // 当期に発生した売掛金は、引当金を使わず全額を貸倒損失にする。
                var fromAllowance = IsCurrentYear(line.OccurredOn, fiscalYear) ? 0m : Math.Min(excludingTax, remainingAllowance);
                remainingAllowance -= fromAllowance;
                // 金額が0の行は、仕訳を作るときに除かれる。
                lines.Add(JournalLine.OfDebit(accounts[SystemAccountCodes.AllowanceForDoubtfulAccounts], fromAllowance));
                lines.Add(JournalLine.OfDebit(accounts[SystemAccountCodes.BadDebtLoss], excludingTax - fromAllowance));
                lines.Add(JournalLine.OfDebit(accounts[SystemAccountCodes.ProvisionalTaxReceived], line.TaxAmount));
                continue;
            }

            if (line.Behavior == LineBehavior.Difference && line.Amount < 0)
            {
                lines.Add(JournalLine.OfCredit(accounts[SystemAccountCodes.MiscellaneousIncome], -line.Amount));
                continue;
            }

            // 振込は、入金先の口座の預金種別（普通・当座）で科目が決まる。
            var debitCode = line.BankAccountId is { } accountId && bankAccounts[accountId] == DepositType.Current
                ? SystemAccountCodes.CurrentDeposit
                : DebitAccount(line.Behavior);
            // 相殺は、買掛金の仕入先ごとの残高を減らすので、仕入先を補助にする。
            lines.Add(JournalLine.OfDebit(accounts[debitCode], line.Amount - line.TaxAmount, supplierId: line.Behavior == LineBehavior.Offset ? line.SupplierId : null));
            lines.Add(JournalLine.OfDebit(accounts[SystemAccountCodes.ProvisionalTaxReceived], line.TaxAmount));
        }

        lines.Add(JournalLine.OfCredit(accounts[SystemAccountCodes.AccountsReceivable], receipt.Total, receipt.CustomerId));
        return lines;
    }

    /// <summary>売掛金の発生日が、貸倒れにした日を含む会計年度（当期）に入るか。</summary>
    /// <param name="occurredOn">売掛金の発生日。</param>
    /// <param name="fiscalYear">貸倒れにした日を含む会計年度。</param>
    /// <returns>当期に発生したなら true。</returns>
    private static bool IsCurrentYear(DateOnly? occurredOn, FiscalYear fiscalYear)
        => occurredOn is { } date && fiscalYear.Contains(date);

    /// <summary>区分の扱いから、借方の勘定科目を決める。</summary>
    /// <param name="behavior">区分の扱い。</param>
    /// <returns>勘定科目コード。</returns>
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

    /// <summary>口座の表示名を作る。</summary>
    /// <param name="code">口座コード。</param>
    /// <param name="bankName">銀行名。</param>
    /// <param name="branchName">支店名。</param>
    /// <param name="depositType">預金の種別。</param>
    /// <param name="accountNumber">口座番号。</param>
    /// <returns>表示名。</returns>
    internal static string BankAccountLabel(string code, string bankName, string branchName, DepositType depositType, string accountNumber)
        => $"{code} {bankName} {branchName} {(depositType == DepositType.Current ? "当座" : "普通")} {accountNumber}";

    /// <summary>口座の表示名を、口座の Id ごとに返す（無効な口座も含む）。</summary>
    /// <param name="ids">口座の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>表示名。</returns>
    private async Task<IReadOnlyDictionary<int, string>> BankAccountLabelsAsync(List<int> ids, CancellationToken ct)
    {
        var accounts = await (
            from a in db.BankAccounts.AsNoTracking()
            join b in db.BankBranches.AsNoTracking() on a.BankBranchId equals b.Id
            where ids.Contains(a.Id)
            select new { a.Id, a.Code, b.BankName, b.BranchName, a.DepositType, a.AccountNumber })
            .ToListAsync(ct);
        return accounts.ToDictionary(a => a.Id, a => BankAccountLabel(a.Code, a.BankName, a.BranchName, a.DepositType, a.AccountNumber));
    }

    /// <summary>明細と仕訳を含めて入金を読み込む。</summary>
    /// <param name="query">入金の問い合わせ。</param>
    /// <param name="id">入金の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>入金。</returns>
    private static async Task<Receipt> FindAsync(IQueryable<Receipt> query, int id, CancellationToken ct)
        => await query.Include(r => r.Lines).Include(r => r.JournalEntry!).ThenInclude(j => j.Lines)
            .SingleOrDefaultAsync(r => r.Id == id, ct)
            ?? throw NotFoundException.For<Receipt>(id);
}
