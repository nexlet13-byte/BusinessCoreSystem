using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Masters.Customers;

public sealed record CustomerListItem(
    int Id, string Code, string Name, string? Phone, string ClosingDayLabel, RevenueRecognitionBasis RevenueRecognitionBasis, bool IsActive);

public sealed record CustomerSearch(string? Keyword = null, bool IncludeInactive = false, int Page = 1);

/// <summary>
/// 得意先マスタの管理。得意先は伝票から参照されるため物理削除せず、「有効」フラグで無効化する。
/// </summary>
public sealed class CustomerService(IAppDbContext db)
{
    public async Task<PagedResult<CustomerListItem>> SearchAsync(CustomerSearch search, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(search);

        var query = db.Customers.AsNoTracking();
        if (!search.IncludeInactive)
        {
            query = query.Where(c => c.IsActive);
        }

        if (!string.IsNullOrWhiteSpace(search.Keyword))
        {
            var k = search.Keyword.Trim();
            query = query.Where(c => c.Code.Contains(k) || c.Name.Contains(k) || (c.NameKana != null && c.NameKana.Contains(k)));
        }

        var page = await query.OrderBy(c => c.Code).ToPagedResultAsync(search.Page, cancellationToken: ct);

        // 請求先がある得意先は、請求先の締日で締める。
        var billingIds = page.Items.Select(c => c.BillingCustomerId).OfType<int>().Distinct().ToList();
        var billing = await db.Customers.AsNoTracking()
            .Where(c => billingIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, ct);

        var items = page.Items
            .Select(c => new CustomerListItem(
                c.Id, c.Code, c.Name, c.Phone,
                c.BillingCustomerId is { } id
                    ? $"請求先：{billing[id].Code}（{billing[id].ClosingSchedule.Label}）"
                    : c.ClosingSchedule.Label,
                c.RevenueRecognitionBasis, c.IsActive))
            .ToList();
        return new PagedResult<CustomerListItem>(items, page.Page, page.PageSize, page.TotalCount);
    }

    public async Task<CustomerInput> GetForEditAsync(int id, CancellationToken ct = default)
    {
        var customer = await db.Customers.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct)
            ?? throw NotFoundException.For<Customer>(id);
        return CustomerInput.From(customer);
    }

    public async Task<int> CreateAsync(CustomerInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        await EnsureCodeIsUniqueAsync(input.Code, excludeId: null, ct);
        await EnsureBillingCustomerAsync(input.BillingCustomerId, new Customer(), ct);

        var customer = new Customer();
        input.ApplyTo(customer);
        db.Customers.Add(customer);
        await db.SaveChangesAsync(ct);
        return customer.Id;
    }

    public async Task UpdateAsync(int id, CustomerInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var customer = await db.Customers.SingleOrDefaultAsync(c => c.Id == id, ct)
            ?? throw NotFoundException.For<Customer>(id);
        await EnsureCodeIsUniqueAsync(input.Code, excludeId: id, ct);
        await EnsureBillingCustomerAsync(input.BillingCustomerId, customer, ct);

        input.ApplyTo(customer);
        if (input.RowVersion is not null)
        {
            db.SetOriginalRowVersion(customer, Convert.FromBase64String(input.RowVersion));
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyException("他のユーザーが先に更新しました。画面を開き直してから、もう一度操作してください。", ex);
        }
    }

    /// <summary>請求先は1段まで（請求先の請求先は作らない）。</summary>
    private async Task EnsureBillingCustomerAsync(int? billingId, Customer customer, CancellationToken ct)
    {
        if (billingId is null)
        {
            return;
        }

        if (billingId == customer.Id)
        {
            throw new DomainException("自社に請求する場合は、請求先を空欄にしてください。");
        }

        var billing = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == billingId, ct);
        if (billing is null || (!billing.IsActive && customer.BillingCustomerId != billingId))
        {
            throw new DomainException("選択した請求先は使えません。");
        }

        if (billing.BillingCustomerId is not null)
        {
            throw new DomainException($"「{billing.Name}」には別の請求先があるため、請求先にできません。");
        }

        if (customer.Id != 0 && await db.Customers.AnyAsync(c => c.BillingCustomerId == customer.Id, ct))
        {
            throw new DomainException("この得意先はほかの得意先の請求先になっているため、請求先を指定できません。");
        }
    }

    private async Task EnsureCodeIsUniqueAsync(string code, int? excludeId, CancellationToken ct)
    {
        var normalized = code.Trim().ToUpperInvariant();
        if (await db.Customers.AnyAsync(c => c.Code == normalized && c.Id != excludeId, ct))
        {
            throw new DomainException($"得意先コード「{normalized}」はすでに使われています。");
        }
    }
}
