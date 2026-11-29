using System.ComponentModel.DataAnnotations;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Lookup;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Masters.DeliveryDestinations;

/// <summary>納入先の登録・更新の入力。</summary>
public sealed class DeliveryDestinationInput
{
    [Display(Name = "得意先")]
    [Required(ErrorMessage = "{0}を選択してください。")]
    public int? CustomerId { get; set; }

    [Display(Name = "納入先コード")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [StringLength(10, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    [RegularExpression("^[A-Za-z0-9-]+$", ErrorMessage = "{0}は半角英数字とハイフンで入力してください。")]
    public string Code { get; set; } = string.Empty;

    [Display(Name = "納入先名")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [StringLength(100, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string Name { get; set; } = string.Empty;

    [Display(Name = "郵便番号")]
    [RegularExpression(@"^\d{3}-?\d{4}$", ErrorMessage = "{0}は 123-4567 の形式で入力してください。")]
    public string? PostalCode { get; set; }

    [Display(Name = "住所")]
    [StringLength(200, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? Address { get; set; }

    [Display(Name = "電話番号")]
    [StringLength(20, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? Phone { get; set; }

    [Display(Name = "有効")]
    public bool IsActive { get; set; } = true;

    public string? RowVersion { get; set; }
}

public sealed record DeliveryDestinationListItem(
    int Id, string CustomerCode, string CustomerName, string Code, string Name, string? Address, bool IsActive);

/// <summary>納入先マスタの管理。</summary>
public sealed class DeliveryDestinationService(IAppDbContext db)
{
    public Task<PagedResult<DeliveryDestinationListItem>> SearchAsync(
        string? keyword, string? customerCode, bool includeInactive, int page, CancellationToken ct = default)
    {
        var destinations = db.DeliveryDestinations.AsNoTracking().Where(d => includeInactive || d.IsActive);
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var k = keyword.Trim();
            var code = MasterLookupService.NormalizeCode(keyword);
            destinations = destinations.Where(d => d.Code.Contains(code) || d.Name.Contains(k));
        }

        var customers = db.Customers.AsNoTracking();
        var customer = MasterLookupService.NormalizeCode(customerCode);
        if (customer.Length > 0)
        {
            customers = customers.Where(c => c.Code == customer);
        }

        return (
            from d in destinations
            join c in customers on d.CustomerId equals c.Id
            orderby c.Code, d.Code
            select new DeliveryDestinationListItem(d.Id, c.Code, c.Name, d.Code, d.Name, d.Address, d.IsActive))
            .ToPagedResultAsync(page, cancellationToken: ct);
    }

    public async Task<DeliveryDestinationInput> GetForEditAsync(int id, CancellationToken ct = default)
    {
        var d = await db.DeliveryDestinations.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw NotFoundException.For<DeliveryDestination>(id);
        return new DeliveryDestinationInput
        {
            CustomerId = d.CustomerId, Code = d.Code, Name = d.Name, PostalCode = d.PostalCode, Address = d.Address,
            Phone = d.Phone, IsActive = d.IsActive, RowVersion = Convert.ToBase64String(d.RowVersion),
        };
    }

    public async Task<int> CreateAsync(DeliveryDestinationInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var destination = new DeliveryDestination { CustomerId = input.CustomerId!.Value };
        if (!await db.Customers.AnyAsync(c => c.Id == destination.CustomerId && c.IsActive, ct))
        {
            throw new DomainException("選択した得意先は使えません。");
        }

        await ApplyAsync(destination, input, excludeId: null, ct);
        db.DeliveryDestinations.Add(destination);
        await db.SaveChangesAsync(ct);
        return destination.Id;
    }

    public async Task UpdateAsync(int id, DeliveryDestinationInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var destination = await db.DeliveryDestinations.SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw NotFoundException.For<DeliveryDestination>(id);
        if (input.CustomerId != destination.CustomerId)
        {
            // 伝票が参照しているので、別の得意先には付け替えない。
            throw new DomainException("納入先の得意先は変更できません。新しい納入先を登録してください。");
        }

        await ApplyAsync(destination, input, id, ct);
        if (input.RowVersion is not null)
        {
            db.SetOriginalRowVersion(destination, Convert.FromBase64String(input.RowVersion));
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

    private async Task ApplyAsync(DeliveryDestination destination, DeliveryDestinationInput input, int? excludeId, CancellationToken ct)
    {
        var code = MasterLookupService.NormalizeCode(input.Code);
        if (await db.DeliveryDestinations.AnyAsync(
            d => d.CustomerId == destination.CustomerId && d.Code == code && d.Id != excludeId, ct))
        {
            throw new DomainException($"納入先コード「{code}」はこの得意先ですでに使われています。");
        }

        destination.Code = code;
        destination.Name = input.Name.Trim();
        destination.PostalCode = input.PostalCode;
        destination.Address = input.Address?.Trim();
        destination.Phone = input.Phone?.Trim();
        destination.IsActive = input.IsActive;
    }
}
