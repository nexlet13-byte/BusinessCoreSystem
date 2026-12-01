using BusinessCore.Application.Abstractions;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Accounting;

public sealed record LedgerPeriod(DateOnly From, DateOnly To);

public sealed record TrialBalanceView(LedgerPeriod Period, IReadOnlyList<TrialBalanceRow> Rows);

/// <summary>総勘定元帳の1行。残高は借方がプラス。</summary>
public sealed record LedgerRow(
    DateOnly Date, string EntryNumber, string CounterAccount, string Description, string? CustomerName,
    decimal Debit, decimal Credit, decimal Balance);

public sealed record LedgerView(
    Account Account, LedgerPeriod Period, decimal Carried, IReadOnlyList<LedgerRow> Rows);

/// <summary>総勘定元帳と試算表の照会。仕訳から毎回集計する。</summary>
public sealed class LedgerService(IAppDbContext db, TimeProvider timeProvider)
{
    private const string Sundry = "諸口";

    /// <summary>
    /// 期間を決める。指定がなければ、期首日から今日まで。2つの会計年度にまたがる指定はできない。
    /// </summary>
    public async Task<LedgerPeriod> ResolvePeriodAsync(DateOnly? from, DateOnly? to, CancellationToken ct = default)
    {
        var closingMonth = await ClosingMonthAsync(ct);
        var today = DateOnly.FromDateTime(timeProvider.GetLocalNow().DateTime);
        var year = FiscalYear.Containing(from ?? to ?? today, closingMonth);
        var start = from ?? year.Start;
        var end = to ?? (today >= start && today <= year.End ? today : year.End);
        if (start > end)
        {
            throw new DomainException("期間の開始日が終了日より後になっています。");
        }

        if (end > year.End)
        {
            throw new DomainException(
                $"期間は1つの会計年度（{year.Start:yyyy/MM/dd}～{year.End:yyyy/MM/dd}）の中で指定してください。");
        }

        return new LedgerPeriod(start, end);
    }

    public async Task<TrialBalanceView> GetTrialBalanceAsync(LedgerPeriod period, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(period);
        var rows = await CalculateAsync(period, customerId: null, ct);
        return new TrialBalanceView(period, rows.Where(r => r.HasActivity).ToList());
    }

    public Task<List<Account>> GetAccountsAsync(CancellationToken ct = default)
        => db.Accounts.AsNoTracking()
            .OrderBy(a => a.Category).ThenBy(a => a.DisplayOrder).ThenBy(a => a.Code)
            .ToListAsync(ct);

    /// <summary>勘定科目の元帳。得意先を指定すると、その得意先の行だけにする（得意先元帳）。</summary>
    public async Task<LedgerView?> GetLedgerAsync(
        string accountCode, LedgerPeriod period, int? customerId = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(period);
        var row = (await CalculateAsync(period, customerId, ct)).FirstOrDefault(r => r.Account.Code == accountCode);
        if (row is null)
        {
            return null;
        }

        var accountId = row.Account.Id;
        var entries = await db.JournalEntries.AsNoTracking().Include(j => j.Lines)
            .Where(j => j.EntryDate >= period.From && j.EntryDate <= period.To
                && j.Lines.Any(l => l.AccountId == accountId && (customerId == null || l.CustomerId == customerId)))
            .OrderBy(j => j.EntryDate).ThenBy(j => j.EntryNumber)
            .ToListAsync(ct);

        var accountNames = await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        var customerIds = entries.SelectMany(e => e.Lines).Select(l => l.CustomerId).OfType<int>().Distinct().ToList();
        var customerNames = await db.Customers.AsNoTracking()
            .Where(c => customerIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.Name, ct);

        var balance = row.Carried;
        var rows = new List<LedgerRow>();
        foreach (var entry in entries)
        {
            var lines = entry.Lines
                .Where(l => l.AccountId == accountId && (customerId is null || l.CustomerId == customerId))
                .OrderBy(l => l.LineNo);
            foreach (var line in lines)
            {
                // 相手科目は反対側の行の科目。2つ以上あれば諸口。
                var counters = entry.Lines
                    .Where(l => line.Debit != 0 ? l.Credit != 0 : l.Debit != 0)
                    .Select(l => l.AccountId).Distinct().ToList();
                balance += line.Debit - line.Credit;
                rows.Add(new LedgerRow(
                    entry.EntryDate, entry.EntryNumber,
                    counters.Count == 1 ? accountNames[counters[0]] : Sundry,
                    entry.Description,
                    line.CustomerId is { } id ? customerNames[id] : null,
                    line.Debit, line.Credit, balance));
            }
        }

        return new LedgerView(row.Account, period, row.Carried, rows);
    }

    private async Task<int> ClosingMonthAsync(CancellationToken ct)
        => await db.CompanyProfiles.AsNoTracking().OrderBy(p => p.Id)
            .Select(p => (int?)p.FiscalClosingMonth).FirstOrDefaultAsync(ct) ?? new CompanyProfile().FiscalClosingMonth;

    private async Task<IReadOnlyList<TrialBalanceRow>> CalculateAsync(LedgerPeriod period, int? customerId, CancellationToken ct)
    {
        var yearStart = FiscalYear.Containing(period.From, await ClosingMonthAsync(ct)).Start;
        var accounts = await db.Accounts.AsNoTracking().ToListAsync(ct);
        var entries = db.JournalEntries.AsNoTracking();

        return TrialBalance.Calculate(
            accounts,
            await SumAsync(entries.Where(j => j.EntryDate < yearStart), customerId, ct),
            await SumAsync(entries.Where(j => j.EntryDate >= yearStart && j.EntryDate < period.From), customerId, ct),
            await SumAsync(entries.Where(j => j.EntryDate >= period.From && j.EntryDate <= period.To), customerId, ct));
    }

    private static async Task<IReadOnlyList<AccountSum>> SumAsync(
        IQueryable<JournalEntry> entries, int? customerId, CancellationToken ct)
    {
        var sums = await entries.SelectMany(j => j.Lines)
            .Where(l => customerId == null || l.CustomerId == customerId)
            .GroupBy(l => l.AccountId)
            .Select(g => new { AccountId = g.Key, Debit = g.Sum(l => l.Debit), Credit = g.Sum(l => l.Credit) })
            .ToListAsync(ct);
        return sums.Select(s => new AccountSum(s.AccountId, s.Debit, s.Credit)).ToList();
    }
}
