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
    /// <summary>得意先の Id。</summary>
    [Display(Name = "得意先")]
    [Required(ErrorMessage = "{0}を選択してください。")]
    public int? CustomerId { get; set; }

    /// <summary>納入先コード。</summary>
    [Display(Name = "納入先コード")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [StringLength(10, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    [RegularExpression("^[A-Za-z0-9-]+$", ErrorMessage = "{0}は半角英数字とハイフンで入力してください。")]
    public string Code { get; set; } = string.Empty;

    /// <summary>納入先名。</summary>
    [Display(Name = "納入先名")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [StringLength(100, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string Name { get; set; } = string.Empty;

    /// <summary>郵便番号。</summary>
    [Display(Name = "郵便番号")]
    [RegularExpression(@"^\d{3}-?\d{4}$", ErrorMessage = "{0}は 123-4567 の形式で入力してください。")]
    public string? PostalCode { get; set; }

    /// <summary>住所。</summary>
    [Display(Name = "住所")]
    [StringLength(200, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? Address { get; set; }

    /// <summary>電話番号。</summary>
    [Display(Name = "電話番号")]
    [StringLength(20, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? Phone { get; set; }

    /// <summary>画面を開いた時点の行バージョン。</summary>
    public string? RowVersion { get; set; }
}

/// <summary>納入先一覧の1行。</summary>
/// <param name="Id">主キー。</param>
/// <param name="CustomerCode">得意先コード。</param>
/// <param name="CustomerName">得意先名。</param>
/// <param name="Code">納入先コード。</param>
/// <param name="Name">納入先名。</param>
/// <param name="Address">住所。</param>
/// <param name="IsActive">有効か。</param>
public sealed record DeliveryDestinationListItem(
    int Id, string CustomerCode, string CustomerName, string Code, string Name, string? Address, bool IsActive);

/// <summary>納入先マスタの管理。</summary>
/// <param name="db">データベース。</param>
public sealed class DeliveryDestinationService(IAppDbContext db)
{
    /// <summary>納入先を検索する。</summary>
    /// <param name="keyword">コードか名称の一部。</param>
    /// <param name="customerCode">得意先コード。</param>
    /// <param name="includeInactive">無効なものも含めるか。</param>
    /// <param name="page">ページ番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧の1ページ分。</returns>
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

    /// <summary>編集画面の入力内容を返す。</summary>
    /// <param name="id">納入先の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>入力内容。</returns>
    public async Task<DeliveryDestinationInput> GetForEditAsync(int id, CancellationToken ct = default)
    {
        var d = await db.DeliveryDestinations.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw NotFoundException.For<DeliveryDestination>(id);
        return new DeliveryDestinationInput
        {
            CustomerId = d.CustomerId, Code = d.Code, Name = d.Name, PostalCode = d.PostalCode, Address = d.Address,
            Phone = d.Phone, RowVersion = Convert.ToBase64String(d.RowVersion),
        };
    }

    /// <summary>納入先を登録する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>登録した Id。</returns>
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

    /// <summary>納入先を更新する。</summary>
    /// <param name="id">納入先の Id。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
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
            db.SetOriginalRowVersion(destination, input.RowVersion);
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

    /// <summary>入力内容を確かめて納入先に反映する。</summary>
    /// <param name="destination">反映先。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="excludeId">重複の確認から除く Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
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
    }
}
