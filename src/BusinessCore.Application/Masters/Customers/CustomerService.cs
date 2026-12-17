using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Masters.Customers;

/// <summary>得意先一覧の1行。</summary>
/// <param name="Id">主キー。</param>
/// <param name="Code">得意先コード。</param>
/// <param name="Name">得意先名。</param>
/// <param name="Phone">電話番号。</param>
/// <param name="ClosingDayLabel">締日の表示。</param>
/// <param name="RevenueRecognitionBasis">売上の計上基準。</param>
/// <param name="IsActive">有効か。</param>
/// <param name="StaffName">営業担当者の氏名。</param>
public sealed record CustomerListItem(
    int Id, string Code, string Name, string? Phone, string ClosingDayLabel, RevenueRecognitionBasis RevenueRecognitionBasis, bool IsActive, string? StaffName);

/// <summary>得意先の検索条件。</summary>
/// <param name="Keyword">コード・名称・カナの一部。</param>
/// <param name="IncludeInactive">無効なものも含めるか。</param>
/// <param name="Page">ページ番号。</param>
public sealed record CustomerSearch(string? Keyword = null, bool IncludeInactive = false, int Page = 1);

/// <summary>請求先を変更しても移らない、得意先の残高と未請求の伝票。</summary>
/// <param name="CurrentBillingCustomerId">保存されている請求先の Id（指定なしは null）。</param>
/// <param name="Receivable">得意先自身の売掛金の残高。</param>
/// <param name="UnbilledSlipCount">まだ請求していない伝票の枚数（出荷取消は除く）。</param>
/// <param name="UnbilledAmount">まだ請求していない伝票の税込金額の合計。</param>
public sealed record BillingChangeImpact(int? CurrentBillingCustomerId, decimal Receivable, int UnbilledSlipCount, decimal UnbilledAmount)
{
    /// <summary>知らせる必要があるか。</summary>
    public bool HasRemaining => Receivable != 0 || UnbilledSlipCount > 0;
}

/// <summary>
/// 得意先マスタの管理。得意先は伝票から参照されるため物理削除せず、「有効」フラグで無効化する。
/// </summary>
/// <param name="db">データベース。</param>
public sealed class CustomerService(IAppDbContext db)
{
    /// <summary>得意先を検索する。</summary>
    /// <param name="search">検索条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧の1ページ分。</returns>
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

        var staffIds = page.Items.Select(c => c.StaffEmployeeId).OfType<int>().Distinct().ToList();
        var staff = await db.Employees.AsNoTracking()
            .Where(e => staffIds.Contains(e.Id))
            .ToDictionaryAsync(e => e.Id, e => e.Name, ct);

        var items = page.Items
            .Select(c => new CustomerListItem(
                c.Id, c.Code, c.Name, c.Phone,
                c.BillingCustomerId is { } id
                    ? $"請求先：{billing[id].Code}（{billing[id].ClosingSchedule.Label}）"
                    : c.ClosingSchedule.Label,
                c.RevenueRecognitionBasis, c.IsActive,
                c.StaffEmployeeId is { } staffId ? staff.GetValueOrDefault(staffId) : null))
            .ToList();
        return new PagedResult<CustomerListItem>(items, page.Page, page.PageSize, page.TotalCount);
    }

    /// <summary>請求先を変更しても移らない、残高と未請求の伝票を調べる。</summary>
    /// <param name="id">得意先の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>残高と未請求の伝票。得意先がなければ null。</returns>
    public async Task<BillingChangeImpact?> GetBillingChangeImpactAsync(int id, CancellationToken ct = default)
    {
        var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct);
        if (customer is null)
        {
            return null;
        }

        var receivable = await (
            from entry in db.JournalEntries
            from line in entry.Lines
            join account in db.Accounts on line.AccountId equals account.Id
            where account.Code == SystemAccountCodes.AccountsReceivable && line.CustomerId == id
            select line.Debit - line.Credit).SumAsync(ct);
        var unbilled = db.SalesSlips.Where(s => s.CustomerId == id && s.InvoiceId == null && !s.IsCashSale && s.Status != SalesSlipStatus.Cancelled);

        return new BillingChangeImpact(
            customer.BillingCustomerId, receivable,
            await unbilled.CountAsync(ct), await unbilled.SumAsync(s => s.AmountExcludingTax + s.TaxAmount, ct));
    }

    /// <summary>編集画面の入力内容を返す。</summary>
    /// <param name="id">得意先の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>入力内容。</returns>
    public async Task<CustomerInput> GetForEditAsync(int id, CancellationToken ct = default)
    {
        var customer = await db.Customers.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct)
            ?? throw NotFoundException.For<Customer>(id);
        return CustomerInput.From(customer);
    }

    /// <summary>得意先を登録する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>登録した Id。</returns>
    public async Task<int> CreateAsync(CustomerInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        await EnsureCodeIsUniqueAsync(input.Code, excludeId: null, ct);
        await EnsureBillingCustomerAsync(input.BillingCustomerId, new Customer(), ct);
        await EnsureSettlementAsync(input, new Customer(), ct);
        await EnsureStaffAsync(input.StaffEmployeeId, new Customer(), ct);

        var customer = new Customer();
        input.ApplyTo(customer);
        db.Customers.Add(customer);
        await db.SaveChangesAsync(ct);
        return customer.Id;
    }

    /// <summary>得意先を更新する。</summary>
    /// <param name="id">得意先の Id。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task UpdateAsync(int id, CustomerInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var customer = await db.Customers.SingleOrDefaultAsync(c => c.Id == id, ct)
            ?? throw NotFoundException.For<Customer>(id);
        await EnsureCodeIsUniqueAsync(input.Code, excludeId: id, ct);
        await EnsureBillingCustomerAsync(input.BillingCustomerId, customer, ct);
        await EnsureSettlementAsync(input, customer, ct);
        await EnsureStaffAsync(input.StaffEmployeeId, customer, ct);

        input.ApplyTo(customer);
        if (input.RowVersion is not null)
        {
            db.SetOriginalRowVersion(customer, input.RowVersion);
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
    /// <param name="billingId">指定した請求先の Id。</param>
    /// <param name="customer">対象の得意先。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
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

        if (billing.SettlementType == SettlementType.Cash)
        {
            throw new DomainException($"「{billing.Name}」は現金の得意先なので、請求先にできません。");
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

    /// <summary>
    /// 現金の得意先のルールを確かめる。請求書を作らないので、請求先は付けられず、ほかの得意先の請求先にもできない。
    /// 掛けから現金に変えるのは、売掛金の残高と、請求前の売上・入金がないときだけ（請求書で請求するものが残らないように）。
    /// </summary>
    /// <param name="input">入力内容。</param>
    /// <param name="customer">対象の得意先（登録前は新しい得意先）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task EnsureSettlementAsync(CustomerInput input, Customer customer, CancellationToken ct)
    {
        if (input.SettlementType != SettlementType.Cash)
        {
            return;
        }

        if (input.BillingCustomerId is not null)
        {
            throw new DomainException("現金の得意先には、請求先を指定できません。");
        }

        if (customer.Id == 0 || customer.SettlementType == SettlementType.Cash)
        {
            return;
        }

        if (await db.Customers.AnyAsync(c => c.BillingCustomerId == customer.Id, ct))
        {
            throw new DomainException("この得意先はほかの得意先の請求先になっているため、現金の得意先にできません。");
        }

        var impact = await GetBillingChangeImpactAsync(customer.Id, ct);
        var unbilledReceipts = await db.Receipts.AnyAsync(r => r.CustomerId == customer.Id && r.InvoiceId == null && r.SalesSlipId == null, ct);
        if (impact is { Receivable: not 0 } || impact is { UnbilledSlipCount: > 0 } || unbilledReceipts)
        {
            throw new DomainException(
                "請求前の売上・入金や売掛金の残高が残っているため、現金の得意先に変えられません。請求書を作り、入金を済ませてから変えてください。");
        }
    }

    /// <summary>営業担当者は在籍中の社員から選ぶ。設定済みの社員は、無効になっていてもそのまま残せる。</summary>
    /// <param name="staffId">指定した社員の Id。</param>
    /// <param name="customer">対象の得意先。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task EnsureStaffAsync(int? staffId, Customer customer, CancellationToken ct)
    {
        if (staffId is null)
        {
            return;
        }

        var staff = await db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == staffId, ct);
        if (staff is null || (!staff.IsActive && customer.StaffEmployeeId != staffId))
        {
            throw new DomainException("選択した営業担当者は使えません。");
        }
    }

    /// <summary>得意先コードが重複していないかを確かめる。</summary>
    /// <param name="code">得意先コード。</param>
    /// <param name="excludeId">確認から除く Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task EnsureCodeIsUniqueAsync(string code, int? excludeId, CancellationToken ct)
    {
        var normalized = code.Trim().ToUpperInvariant();
        if (await db.Customers.AnyAsync(c => c.Code == normalized && c.Id != excludeId, ct))
        {
            throw new DomainException($"得意先コード「{normalized}」はすでに使われています。");
        }
    }
}
