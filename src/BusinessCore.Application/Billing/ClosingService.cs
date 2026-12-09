using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Lookup;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Billing;

/// <summary>締める前の確認の1行。</summary>
/// <param name="Warning">締日でない日付で1社だけ締める場合などの注意。</param>
/// <param name="Blocked">締められない理由。</param>
public sealed record ClosingCandidate(
    int CustomerId, string Code, string Name, string ScheduleLabel, int SlipCount, ClosingSummary Summary,
    DateOnly DueDate, string? Warning, string? Blocked);

/// <summary>
/// 請求締め（繰越方式）。締日が合う請求先をまとめて締めるのが基本で、1社だけを指定して締めることもできる。
/// 締めは1回の保存でまとめて反映する（途中で失敗したら、どの請求書も作らない）。
/// </summary>
public sealed class ClosingService(IAppDbContext db, IDocumentNumberGenerator numbers)
{
    public async Task<IReadOnlyList<ClosingCandidate>> PreviewAsync(
        DateOnly closingDate, string? customerCode, CancellationToken ct = default)
    {
        var code = MasterLookupService.NormalizeCode(customerCode);
        var single = code.Length > 0;

        var query = BillingCustomers.Query(db).AsNoTracking();
        if (single)
        {
            query = query.Where(c => c.Code == code);
        }

        var customers = await query.OrderBy(c => c.Code).ToListAsync(ct);
        if (single && customers.Count == 0)
        {
            throw new DomainException($"請求先の得意先「{code}」はありません（請求先を持つ得意先は、請求先で締めます）。");
        }

        var context = await LoadContextAsync(ct);
        var candidates = new List<ClosingCandidate>();
        foreach (var customer in customers)
        {
            var schedule = customer.ClosingSchedule;
            var isClosingDay = schedule.ClosingDateFor(closingDate) == closingDate;
            if (!single && !isClosingDay)
            {
                continue;
            }

            var target = await TargetAsync(db.SalesSlips.AsNoTracking(), db.Receipts.AsNoTracking(), customer.Id, closingDate, ct);
            var last = await LastInvoiceAsync(customer.Id, ct);
            var summary = ClosingSummary.Calculate(
                last?.BilledAmount ?? 0, target.Slips, target.Receipts, context.Rounding(customer));
            // 都度締めは、新しい売上・入金がなければ締めない（繰越だけの請求書を作らない）。
            var hasActivity = target.Slips.Count > 0 || target.Receipts.Count > 0
                || (customer.ClosingType != ClosingType.PerTransaction && summary.BilledAmount != 0);
            if (!single && !hasActivity)
            {
                continue;
            }

            var blocked = !hasActivity ? "締める売上・入金・残高がありません。"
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

    /// <summary>指定した請求先を締め、作った請求書の番号を返す。</summary>
    public async Task<IReadOnlyList<string>> CloseAsync(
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
            .Where(a => a.Code == SystemAccountCodes.AccountsReceivable || a.Code == SystemAccountCodes.ProvisionalTaxReceived)
            .ToDictionaryAsync(a => a.Code, a => a.Id, ct);

        var created = new List<Invoice>();
        foreach (var customer in customers)
        {
            var target = await TargetAsync(db.SalesSlips, db.Receipts, customer.Id, closingDate, ct);
            var last = await LastInvoiceAsync(customer.Id, ct, tracking: true);
            if (last is not null)
            {
                // 前回の請求書を保存の条件に入れる（同時に前回の締めが取り消されたら、繰越が狂うので保存させない）。
                db.MarkModified(last);
            }

            var previous = last?.BilledAmount ?? 0;
            var perTransaction = customer.ClosingType == ClosingType.PerTransaction;

            if (!perTransaction && last?.ClosingDate >= closingDate)
            {
                throw new DomainException($"{customer.Name}は {last.ClosingDate:yyyy/MM/dd} まで締め済みです。");
            }

            if (target.Slips.Count == 0 && target.Receipts.Count == 0 && (previous == 0 || perTransaction))
            {
                throw new DomainException($"{customer.Name}には締める売上・入金・残高がありません。");
            }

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
                var summary = ClosingSummary.Calculate(previous, slips, receipts, context.Rounding(customer));
                var journalNumber = summary.TaxAdjustment != 0 ? await numbers.NextAsync(DocumentType.Journal, ct) : string.Empty;
                var invoiceNumber = await numbers.NextAsync(DocumentType.Invoice, ct);

                var invoice = Invoice.Close(
                    invoiceNumber, customer.Id, invoiceDate, perTransaction ? date : lastDate?.AddDays(1), context.DueDate(customer, invoiceDate),
                    perTransaction, summary, slips, receipts,
                    amount => JournalEntry.Create(
                        journalNumber, invoiceDate, $"消費税の調整 {invoiceNumber}",
                        [
                            JournalLine.OfDebit(accounts[SystemAccountCodes.AccountsReceivable], amount, customer.Id),
                            JournalLine.OfCredit(accounts[SystemAccountCodes.ProvisionalTaxReceived], amount),
                        ]));

                db.Invoices.Add(invoice);
                created.Add(invoice);
                previous = invoice.BilledAmount;
                lastDate = invoiceDate;
                receipts = [];
            }
        }

        await SaveAsync(ct);
        return created.Select(i => i.InvoiceNumber).ToList();
    }

    /// <summary>締めを取り消す。取り消せるのは、その請求先の一番新しい請求書だけ。</summary>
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

        if (!string.IsNullOrEmpty(rowVersion))
        {
            db.SetOriginalRowVersion(invoice, Convert.FromBase64String(rowVersion));
        }

        await SaveAsync(ct);
    }

    private sealed record Context(CompanyProfile? Company, WorkingDayCalendar Calendar)
    {
        public Domain.Tax.RoundingMode Rounding(Customer customer) => TradeSettings.Resolve(Company, customer).TaxRounding;

        public DateOnly DueDate(Customer customer, DateOnly closingDate)
            => customer.PaymentDueDateFor(closingDate, Calendar, Company?.HolidayAdjustment ?? HolidayAdjustment.Next);
    }

    private async Task<Context> LoadContextAsync(CancellationToken ct)
        => new(
            await db.CompanyProfiles.AsNoTracking().OrderBy(p => p.Id).FirstOrDefaultAsync(ct),
            new WorkingDayCalendar(await db.Holidays.AsNoTracking().Select(h => h.Date).ToListAsync(ct)));

    /// <summary>締日までの、まだ請求していない売上（請求日で判定。赤伝を含む）と入金（取消を含む）。</summary>
    private static async Task<(List<SalesSlip> Slips, List<Receipt> Receipts)> TargetAsync(
        IQueryable<SalesSlip> slips, IQueryable<Receipt> receipts, int customerId, DateOnly closingDate, CancellationToken ct)
        => (
            await slips.Include(s => s.Taxes)
                .Where(s => s.BillingCustomerId == customerId && s.InvoiceId == null && s.BillingDate != null && s.BillingDate <= closingDate
                    && (s.Status == SalesSlipStatus.Posted || s.Status == SalesSlipStatus.Reversed))
                .OrderBy(s => s.BillingDate).ThenBy(s => s.SlipNumber)
                .ToListAsync(ct),
            await receipts
                .Where(r => r.CustomerId == customerId && r.InvoiceId == null && r.ReceiptDate <= closingDate)
                .OrderBy(r => r.ReceiptDate).ThenBy(r => r.ReceiptNumber)
                .ToListAsync(ct));

    private Task<Invoice?> LastInvoiceAsync(int customerId, CancellationToken ct, bool tracking = false)
        => (tracking ? db.Invoices : db.Invoices.AsNoTracking())
            .Where(i => i.CustomerId == customerId && i.Status == InvoiceStatus.Issued)
            .OrderByDescending(i => i.ClosingDate).ThenByDescending(i => i.InvoiceNumber)
            .FirstOrDefaultAsync(ct);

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
