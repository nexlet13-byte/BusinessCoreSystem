using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Accounting;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Accounting;

/// <summary>仕訳帳の照会。</summary>
public sealed class JournalService(IAppDbContext db)
{
    /// <summary>日付の新しい順（同じ日は番号の降順）。</summary>
    public async Task<PagedResult<JournalView>> SearchAsync(DateOnly? from, DateOnly? to, int page, CancellationToken ct = default)
    {
        var query = db.JournalEntries.AsNoTracking().Include(j => j.Lines).AsQueryable();
        if (from is { } f)
        {
            query = query.Where(j => j.EntryDate >= f);
        }

        if (to is { } t)
        {
            query = query.Where(j => j.EntryDate <= t);
        }

        var result = await query.OrderByDescending(j => j.EntryDate).ThenByDescending(j => j.EntryNumber)
            .ToPagedResultAsync(page, cancellationToken: ct);
        var views = await ToViewsAsync(result.Items, ct);
        return new PagedResult<JournalView>(views, result.Page, result.PageSize, result.TotalCount);
    }

    public async Task<JournalView?> FindByNumberAsync(string number, CancellationToken ct = default)
    {
        var entry = await db.JournalEntries.AsNoTracking().Include(j => j.Lines)
            .FirstOrDefaultAsync(j => j.EntryNumber == number, ct);
        return entry is null ? null : (await ToViewsAsync([entry], ct))[0];
    }

    /// <summary>仕訳の明細に、勘定科目と補助（得意先）の名称を付ける。</summary>
    public async Task<IReadOnlyList<JournalView>> ToViewsAsync(IReadOnlyList<JournalEntry> entries, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var lines = entries.SelectMany(e => e.Lines).ToList();
        var accountIds = lines.Select(l => l.AccountId).Distinct().ToList();
        var customerIds = lines.Select(l => l.CustomerId).OfType<int>().Distinct().ToList();
        var accounts = await db.Accounts.AsNoTracking().Where(a => accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        var customers = await db.Customers.AsNoTracking()
            .Where(c => customerIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.Name, ct);

        return entries
            .Select(e => new JournalView(
                e.EntryNumber, e.EntryDate, e.Description,
                e.Lines.OrderBy(l => l.LineNo)
                    .Select(l => new JournalLineView(
                        accounts[l.AccountId].Code, accounts[l.AccountId].Name,
                        l.CustomerId is { } id ? customers[id] : null, l.Debit, l.Credit))
                    .ToList()))
            .ToList();
    }
}
