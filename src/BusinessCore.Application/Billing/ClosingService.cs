using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Lookup;
using BusinessCore.Application.Reports;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Billing;

/// <summary>締める前の確認の1行。</summary>
/// <param name="Warning">臨時の締め（指定した日が締日でない）の注意。注意のある行は、初めはチェックしない。</param>
/// <param name="Blocked">締められない理由。</param>
/// <param name="CustomerId">請求先の Id。</param>
/// <param name="Code">得意先コード。</param>
/// <param name="Name">得意先名。</param>
/// <param name="ScheduleLabel">締日の表示。</param>
/// <param name="SlipCount">対象の売上伝票の枚数。</param>
/// <param name="Summary">締めの計算結果。</param>
/// <param name="DueDate">入金予定日。</param>
public sealed record ClosingCandidate(
    int CustomerId, string Code, string Name, string ScheduleLabel, int SlipCount, ClosingSummary Summary,
    DateOnly DueDate, string? Warning, string? Blocked);

/// <summary>
/// 請求締め（繰越方式）。締日が合う請求先をまとめて締めるのが基本で、得意先コードの範囲を指定して締めることもできる。
/// 締めは1回の保存でまとめて反映する（途中で失敗したら、どの請求書も作らない）。
/// </summary>
/// <param name="db">データベース。</param>
/// <param name="numbers">伝票番号の採番。</param>
/// <param name="currentUser">ログイン中のユーザー。</param>
/// <param name="prints">印字するマスタの内容。</param>
public sealed class ClosingService(
    IAppDbContext db, IDocumentNumberGenerator numbers, ICurrentUser currentUser, PrintSnapshotFactory prints)
{
    /// <summary>締める前の確認の一覧を作る。</summary>
    /// <param name="closingDate">締日。</param>
    /// <param name="customerCodeFrom">得意先コードの開始。空なら下限なし。</param>
    /// <param name="customerCodeTo">得意先コードの終了。空なら上限なし。開始と終了が両方とも空なら、締日が合う請求先だけを対象にする。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>締めの候補。</returns>
    public async Task<IReadOnlyList<ClosingCandidate>> PreviewAsync(
        DateOnly closingDate, string? customerCodeFrom, string? customerCodeTo, CancellationToken ct = default)
    {
        var from = MasterLookupService.NormalizeCode(customerCodeFrom);
        var to = MasterLookupService.NormalizeCode(customerCodeTo);
        // 範囲を指定した場合は、締日でない得意先も臨時の締めとして出す。
        var ranged = from.Length > 0 || to.Length > 0;
        // 開始と終了が同じなら1社の指定。締めるものがなくても、理由を付けて出す。
        var single = from.Length > 0 && from == to;
        var query = BillingCustomers.Query(db).AsNoTracking();
        if (from.Length > 0)
        {
            query = query.Where(c => string.Compare(c.Code, from) >= 0);
        }

        if (to.Length > 0)
        {
            query = query.Where(c => string.Compare(c.Code, to) <= 0);
        }

        var customers = await query.OrderBy(c => c.Code).ToListAsync(ct);
        if (ranged && customers.Count == 0)
        {
            // コードの前後は、一覧の並びと同じくデータベースの並び順で判定する（ハイフンを含むコードは、文字コード順と違う）。
            // 開始と終了を入れ替えると得意先があるなら、指定の順が逆。
            if (!single && from.Length > 0 && to.Length > 0 && await BillingCustomers.Query(db)
                    .AnyAsync(c => string.Compare(c.Code, to) >= 0 && string.Compare(c.Code, from) <= 0, ct))
            {
                throw new DomainException("得意先コードは、開始が終了より後にならないように指定してください。");
            }

            if (single && await db.Customers.AnyAsync(c => c.Code == from && c.SettlementType == SettlementType.Cash, ct))
            {
                throw new DomainException($"「{from}」は現金の得意先なので、請求書は作りません（売上と同時に現金の入金を登録します）。");
            }

            throw new DomainException(single
                ? $"請求先の得意先「{from}」はありません（請求先を持つ得意先は、請求先で締めます）。"
                : "指定した範囲に、請求先の得意先はありません。");
        }

        var context = await LoadContextAsync(ct);
        var candidates = new List<ClosingCandidate>();
        foreach (var customer in customers)
        {
            var schedule = customer.ClosingSchedule;
            var isClosingDay = schedule.ClosingDateFor(closingDate) == closingDate;
            if (!ranged && !isClosingDay)
            {
                continue;
            }

            var target = await TargetAsync(db.SalesSlips.AsNoTracking(), db.Receipts.AsNoTracking(), customer.Id, closingDate, ct);
            var last = await LastInvoiceAsync(customer.Id, ct);
            var opening = await OpeningAsync(customer.Id, last, ct);
            var summary = ClosingSummary.Calculate(
                last?.BilledAmount ?? opening?.BillingBalance ?? 0, target.Slips, target.Receipts, context.Rounding(customer),
                opening?.Migration);
            // 都度締めは、新しい売上・入金がなければ締めない（繰越だけの請求書を作らない）。
            var hasActivity = target.Slips.Count > 0 || target.Receipts.Count > 0 || summary.Migration is not null
                || (customer.ClosingType != ClosingType.PerTransaction && summary.BilledAmount != 0);
            // 取引をやめた（無効な）得意先は、締めるものがなければ、1社を指定しても出さない。
            if (!hasActivity && (!single || !customer.IsActive))
            {
                continue;
            }

            var blocked = !hasActivity ? "締める売上・入金・残高がありません。"
                : closingDate <= opening?.CutoverDate ? CutoverMessage(opening.CutoverDate)
                : schedule.Type == ClosingType.Monthly && last?.ClosingDate >= closingDate
                    ? $"{last.ClosingDate:yyyy/MM/dd} まで締め済みです。"
                    : null;
            var warning = isClosingDay ? null : "この得意先の締日ではありません（臨時の締めになります）。";
            candidates.Add(new ClosingCandidate(
                customer.Id, customer.Code, customer.Name, schedule.Label, target.Slips.Count, summary,
                context.DueDate(customer, closingDate), warning, blocked));
        }

        return candidates;
    }

    /// <summary>指定した請求先を締め、作った請求書の Id を返す。</summary>
    /// <param name="closingDate">締日。</param>
    /// <param name="customerIds">締める請求先の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>作った請求書の Id。</returns>
    public async Task<IReadOnlyList<int>> CloseAsync(
        DateOnly closingDate, IReadOnlyCollection<int> customerIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(customerIds);
        if (customerIds.Count == 0)
        {
            throw new DomainException("締める請求先を選択してください。");
        }

        var context = await LoadContextAsync(ct);
        var customers = await BillingCustomers.Query(db).AsNoTracking()
            .Where(c => customerIds.Contains(c.Id))
            .OrderBy(c => c.Code)
            .ToListAsync(ct);
        if (customers.Count != customerIds.Distinct().Count())
        {
            throw new DomainException("締められない請求先が含まれています。画面を開き直してから、もう一度選択してください。");
        }

        var accounts = await db.Accounts.AsNoTracking()
            .Where(a => a.Code == SystemAccountCodes.AccountsReceivable || a.Code == SystemAccountCodes.ProvisionalTaxReceived
                || a.Code == SystemAccountCodes.Sales)
            .ToDictionaryAsync(a => a.Code, a => a.Id, ct);

        var created = new List<Invoice>();
        foreach (var customer in customers)
        {
            created.AddRange(await CloseCustomerAsync(customer, closingDate, context, accounts, ct));
        }

        await SaveAsync(ct);
        return created.Select(i => i.Id).ToList();
    }

    /// <summary>1つの請求先を締め、請求書（都度締めは伝票ごと、日付締めは1枚）を作って保存の対象にする。</summary>
    /// <param name="customer">締める請求先。</param>
    /// <param name="closingDate">締日。</param>
    /// <param name="context">会社の設定と営業日の暦。</param>
    /// <param name="accounts">締めの仕訳に使う勘定科目の Id（科目コードで引く）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>作った請求書（まだ保存していない）。</returns>
    private async Task<List<Invoice>> CloseCustomerAsync(
        Customer customer, DateOnly closingDate, Context context, Dictionary<string, int> accounts, CancellationToken ct)
    {
        var created = new List<Invoice>();
        var target = await TargetAsync(db.SalesSlips, db.Receipts, customer.Id, closingDate, ct);
        var last = await LastInvoiceAsync(customer.Id, ct, tracking: true);
        if (last is not null)
        {
            // 前回の請求書を保存の条件に入れる（同時に前回の締めが取り消されたら、繰越が狂うので保存させない）。
            db.MarkModified(last);
        }

        var opening = await OpeningAsync(customer.Id, last, ct, tracking: true);
        if (opening is not null)
        {
            // 開始残高も保存の条件に入れる（同時に取り消されたら保存させない）。
            db.MarkModified(opening);
        }

        var previous = last?.BilledAmount ?? opening?.BillingBalance ?? 0;
        var migration = opening?.Migration;
        var perTransaction = customer.ClosingType == ClosingType.PerTransaction;

        EnsureClosable(customer, closingDate, last, opening, target, previous);

        // 都度締めは伝票ごとに請求書を作る（入金は最初の請求書に載せる）。日付締めは1枚にまとめる。
        var groups = perTransaction && target.Slips.Count > 0
            ? target.Slips.Select(s => (Date: s.BillingDate!.Value, Slips: new List<SalesSlip> { s })).ToList()
            : [(Date: closingDate, Slips: target.Slips)];
        var receipts = target.Receipts;
        var lastDate = last?.ClosingDate;

        foreach (var (date, slips) in groups)
        {
            // 後から登録した伝票でも、締日は前回の締日より前に戻さない。
            var invoiceDate = perTransaction
                ? new[] { date, lastDate ?? date, receipts.Select(r => r.ReceiptDate).DefaultIfEmpty(date).Max() }.Max()
                : date;
            var summary = ClosingSummary.Calculate(previous, slips, receipts, context.Rounding(customer), migration);
            var journalNumber = (summary.TaxAdjustment != 0 || summary.IncludedTaxAdjustment != 0) ? await numbers.NextAsync(DocumentType.Journal, ct) : string.Empty;
            var invoiceNumber = await numbers.NextAsync(DocumentType.Invoice, ct);

            var invoice = Invoice.Close(
                invoiceNumber, customer.Id, invoiceDate,
                perTransaction ? date : lastDate?.AddDays(1) ?? opening?.ClosingDate.AddDays(1), context.DueDate(customer, invoiceDate),
                perTransaction, summary, slips, receipts,
                (included, other) => JournalEntry.Create(
                    JournalSourceType.ClosingAdjustment,
                    journalNumber, invoiceDate, $"消費税の調整 {invoiceNumber}",
                    [
                        // 内税の明細に含まれる消費税の差は、売上（税抜）と仮受消費税の間で動かす（売掛金は動かない）。
                        JournalLine.OfDebit(accounts[SystemAccountCodes.Sales], included),
                        JournalLine.OfCredit(accounts[SystemAccountCodes.ProvisionalTaxReceived], included),
                        // 残りの差は、請求額（売掛金）が動く。
                        JournalLine.OfDebit(accounts[SystemAccountCodes.AccountsReceivable], other, customer.Id),
                        JournalLine.OfCredit(accounts[SystemAccountCodes.ProvisionalTaxReceived], other),
                    ]));

            // 締めた時点の会社と得意先の内容を残す（再発行しても変わらないように）。
            var print = await prints.ForInvoiceAsync(customer.Id, currentUser.UserName, slips, ct);
            invoice.RecordPrintSnapshot(print?.ToJson());

            db.Invoices.Add(invoice);
            created.Add(invoice);
            previous = invoice.BilledAmount;
            lastDate = invoiceDate;
            receipts = [];
            migration = null;
        }

        return created;
    }

    /// <summary>請求先を締められる状態かを確かめる。締められなければ、理由を DomainException で伝える。</summary>
    /// <param name="customer">締める請求先。</param>
    /// <param name="closingDate">締日。</param>
    /// <param name="last">前回の請求書。なければ null。</param>
    /// <param name="opening">開始残高。なければ null。</param>
    /// <param name="target">締める対象の売上と入金。</param>
    /// <param name="previous">前回の請求額（なければ開始残高の請求残高、それもなければ 0）。</param>
    private static void EnsureClosable(
        Customer customer, DateOnly closingDate, Invoice? last, OpeningBalance? opening,
        (List<SalesSlip> Slips, List<Receipt> Receipts) target, decimal previous)
    {
        var perTransaction = customer.ClosingType == ClosingType.PerTransaction;
        var migration = opening?.Migration;
        if (!perTransaction && last?.ClosingDate >= closingDate)
        {
            throw new DomainException($"{customer.Name}は {last.ClosingDate:yyyy/MM/dd} まで締め済みです。");
        }

        if (closingDate <= opening?.CutoverDate)
        {
            throw new DomainException($"{customer.Name}は、{CutoverMessage(opening.CutoverDate)}");
        }

        if (target.Slips.Count == 0 && target.Receipts.Count == 0 && migration is null && (previous == 0 || perTransaction))
        {
            throw new DomainException($"{customer.Name}には締める売上・入金・残高がありません。");
        }
    }

    /// <summary>締めを取り消す。取り消せるのは、その請求先の一番新しい請求書だけ。</summary>
    /// <param name="invoiceId">請求書の Id。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task CancelAsync(int invoiceId, string rowVersion, CancellationToken ct = default)
    {
        var invoice = await db.Invoices
            .Include(i => i.JournalEntry!).ThenInclude(j => j.Lines)
            .SingleOrDefaultAsync(i => i.Id == invoiceId, ct)
            ?? throw NotFoundException.For<Invoice>(invoiceId);

        var last = await LastInvoiceAsync(invoice.CustomerId, ct);
        if (invoice.Status == InvoiceStatus.Issued && last?.Id != invoice.Id)
        {
            throw new DomainException($"先に新しい請求書 {last?.InvoiceNumber} の締めを取り消してください。");
        }

        var slips = await db.SalesSlips.Where(s => s.InvoiceId == invoiceId).ToListAsync(ct);
        var receipts = await db.Receipts.Where(r => r.InvoiceId == invoiceId).ToListAsync(ct);
        var journalNumber = invoice.JournalEntry is null ? string.Empty : await numbers.NextAsync(DocumentType.Journal, ct);

        invoice.Cancel(slips, receipts, j => j.Reverse(journalNumber, invoice.ClosingDate, $"締めの取消 {invoice.InvoiceNumber}"));

        db.SetOriginalRowVersion(invoice, rowVersion);

        await SaveAsync(ct);
    }

    /// <summary>締めの計算に使う会社の設定と休日。</summary>
    /// <param name="Company">自社情報。</param>
    /// <param name="Calendar">営業日の判定。</param>
    private sealed record Context(CompanyProfile? Company, WorkingDayCalendar Calendar)
    {
        /// <summary>得意先の消費税の端数処理を返す。</summary>
        /// <param name="customer">得意先。</param>
        /// <returns>端数処理方法。</returns>
        public Domain.Tax.RoundingMode Rounding(Customer customer) => TradeSettings.Resolve(Company, customer).TaxRounding;

        /// <summary>得意先の入金予定日を返す。</summary>
        /// <param name="customer">得意先。</param>
        /// <param name="closingDate">締日。</param>
        /// <returns>休日を調整した入金予定日。</returns>
        public DateOnly DueDate(Customer customer, DateOnly closingDate)
            => customer.PaymentDueDateFor(closingDate, Calendar, Company?.HolidayAdjustment ?? HolidayAdjustment.Next);
    }

    /// <summary>会社の設定と休日を読み込む。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>締めの計算に使う情報。</returns>
    private async Task<Context> LoadContextAsync(CancellationToken ct)
        => new(
            await db.CompanyProfiles.AsNoTracking().OrderBy(p => p.Id).FirstOrDefaultAsync(ct),
            new WorkingDayCalendar(await db.Holidays.AsNoTracking().Select(h => h.Date).ToListAsync(ct)));

    /// <summary>締日までの、まだ請求していない売上（請求日で判定。赤伝を含む）と入金（取消を含む）。</summary>
    /// <param name="slips">売上伝票の問い合わせ。</param>
    /// <param name="receipts">入金の問い合わせ。</param>
    /// <param name="customerId">請求先の Id。</param>
    /// <param name="closingDate">締日。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>締めの対象の売上と入金。</returns>
    private static async Task<(List<SalesSlip> Slips, List<Receipt> Receipts)> TargetAsync(
        IQueryable<SalesSlip> slips, IQueryable<Receipt> receipts, int customerId, DateOnly closingDate, CancellationToken ct)
        => (
            await slips.Include(s => s.Taxes).Billable()
                .Where(s => s.BillingCustomerId == customerId && s.BillingDate <= closingDate)
                .OrderBy(s => s.BillingDate).ThenBy(s => s.SlipNumber)
                .ToListAsync(ct),
            await receipts.NotInvoiced()
                .Where(r => r.CustomerId == customerId && r.ReceiptDate <= closingDate)
                .OrderBy(r => r.ReceiptDate).ThenBy(r => r.ReceiptNumber)
                .ToListAsync(ct));

    /// <summary>請求先の一番新しい請求書を返す。</summary>
    /// <param name="customerId">請求先の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <param name="tracking">変更を追跡するか。</param>
    /// <returns>請求書（なければ null）。</returns>
    private Task<Invoice?> LastInvoiceAsync(int customerId, CancellationToken ct, bool tracking = false)
        => (tracking ? db.Invoices : db.Invoices.AsNoTracking())
            .Where(i => i.CustomerId == customerId && i.Status == InvoiceStatus.Issued)
            .OrderByDescending(i => i.ClosingDate).ThenByDescending(i => i.InvoiceNumber)
            .FirstOrDefaultAsync(ct);

    /// <summary>最初の締めに使う開始残高を返す。締めた請求書があれば、使い終わっているので null。</summary>
    /// <param name="customerId">請求先の Id。</param>
    /// <param name="last">請求先の一番新しい請求書。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <param name="tracking">変更を追跡するか。</param>
    /// <returns>開始残高（使わなければ null）。</returns>
    private async Task<OpeningBalance?> OpeningAsync(int customerId, Invoice? last, CancellationToken ct, bool tracking = false)
        => last is not null
            ? null
            : await (tracking ? db.OpeningBalances : db.OpeningBalances.AsNoTracking())
                .FirstOrDefaultAsync(o => o.CustomerId == customerId && o.Status == OpeningBalanceStatus.Active, ct);

    /// <summary>切替日以前の締日では締められないことを伝える文。</summary>
    /// <param name="cutoverDate">開始残高の切替日。</param>
    /// <returns>エラーの文。</returns>
    private static string CutoverMessage(DateOnly cutoverDate)
        => $"開始残高の切替日（{cutoverDate:yyyy/MM/dd}）より後の締日で締めてください。";

    /// <summary>請求の変更を保存し、同時更新や二重の締めを分かるエラーにする。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyException("他のユーザーが先に更新しました。画面を開き直してから、もう一度操作してください。", ex);
        }
        catch (DbUpdateException ex) when (ex.InnerException?.Message.Contains("IX_Invoices_CustomerId_ClosingDate", StringComparison.Ordinal) == true)
        {
            throw new DomainException("同じ請求先の同じ締日は、他のユーザーが先に締めました。画面を開き直してください。");
        }
    }
}
