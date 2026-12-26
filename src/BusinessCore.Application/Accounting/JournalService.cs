using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Lookup;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Accounting;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Accounting;

/// <summary>仕訳帳の照会。</summary>
/// <param name="db">データベース。</param>
public sealed class JournalService(IAppDbContext db)
{
    /// <summary>日付の新しい順（同じ日は番号の降順）。</summary>
    /// <param name="from">開始日。</param>
    /// <param name="to">終了日。</param>
    /// <param name="page">ページ番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>仕訳の1ページ分。</returns>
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

    /// <summary>仕訳番号で仕訳を探す。</summary>
    /// <param name="number">仕訳番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>仕訳（なければ null）。</returns>
    public async Task<JournalView?> FindByNumberAsync(string number, CancellationToken ct = default)
    {
        var normalized = DocumentNumbers.Upgrade(MasterLookupService.NormalizeCode(number));
        var entry = await db.JournalEntries.AsNoTracking().Include(j => j.Lines)
            .FirstOrDefaultAsync(j => j.EntryNumber == normalized, ct);
        return entry is null ? null : (await ToViewsAsync([entry], ct))[0];
    }

    /// <summary>仕訳の明細に、勘定科目と補助（得意先・仕入先）の名称を付ける。</summary>
    /// <param name="entries">仕訳。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面表示用の仕訳。</returns>
    public async Task<IReadOnlyList<JournalView>> ToViewsAsync(IReadOnlyList<JournalEntry> entries, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var lines = entries.SelectMany(e => e.Lines).ToList();
        var accountIds = lines.Select(l => l.AccountId).Distinct().ToList();
        var customerIds = lines.Select(l => l.CustomerId).OfType<int>().Distinct().ToList();
        var supplierIds = lines.Select(l => l.SupplierId).OfType<int>().Distinct().ToList();
        var accounts = await db.Accounts.AsNoTracking().Where(a => accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        var customers = await db.Customers.AsNoTracking()
            .Where(c => customerIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var suppliers = await db.Suppliers.AsNoTracking()
            .Where(s => supplierIds.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, s => s.Name, ct);

        return entries
            .Select(e => new JournalView(
                e.SourceType, e.EntryNumber, e.EntryDate, e.Description,
                e.Lines.OrderBy(l => l.LineNo)
                    .Select(l => new JournalLineView(
                        accounts[l.AccountId].Code, accounts[l.AccountId].Name,
                        l.CustomerId is { } id ? customers[id] : l.SupplierId is { } sid ? suppliers[sid] : null, l.Debit, l.Credit))
                    .ToList()))
            .ToList();
    }
}
