using System.ComponentModel.DataAnnotations;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Masters.Holidays;

/// <summary>休日の登録・更新の入力。</summary>
public sealed class HolidayInput
{
    [Display(Name = "日付")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [DataType(DataType.Date)]
    public DateOnly? Date { get; set; }

    [Display(Name = "名称")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [StringLength(Holiday.NameMaxLength, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string Name { get; set; } = string.Empty;

    public string? RowVersion { get; set; }
}

public sealed record HolidayListItem(int Id, DateOnly Date, string Name);

/// <summary>
/// 休日マスタの管理。ほかのマスタと違い、伝票から参照されないので、誤って登録した日は削除できる。
/// </summary>
public sealed class HolidayService(IAppDbContext db)
{
    public async Task<IReadOnlyList<HolidayListItem>> ListAsync(int year, CancellationToken ct = default)
    {
        var from = new DateOnly(year, 1, 1);
        var to = new DateOnly(year, 12, 31);
        return await db.Holidays.AsNoTracking()
            .Where(h => h.Date >= from && h.Date <= to)
            .OrderBy(h => h.Date)
            .Select(h => new HolidayListItem(h.Id, h.Date, h.Name))
            .ToListAsync(ct);
    }

    /// <summary>登録されている年（一覧の年の選択肢）。</summary>
    public async Task<IReadOnlyList<int>> YearsAsync(CancellationToken ct = default)
        => await db.Holidays.AsNoTracking().Select(h => h.Date.Year).Distinct().OrderBy(y => y).ToListAsync(ct);

    public async Task<HolidayInput> GetForEditAsync(int id, CancellationToken ct = default)
    {
        var h = await db.Holidays.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw NotFoundException.For<Holiday>(id);
        return new HolidayInput { Date = h.Date, Name = h.Name, RowVersion = Convert.ToBase64String(h.RowVersion) };
    }

    public async Task CreateAsync(HolidayInput input, CancellationToken ct = default)
    {
        var holiday = new Holiday();
        await ApplyAsync(holiday, input, excludeId: null, ct);
        db.Holidays.Add(holiday);
        await db.SaveChangesAsync(ct);
    }

    public async Task UpdateAsync(int id, HolidayInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var holiday = await db.Holidays.SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw NotFoundException.For<Holiday>(id);
        await ApplyAsync(holiday, input, id, ct);
        if (input.RowVersion is not null)
        {
            db.SetOriginalRowVersion(holiday, Convert.FromBase64String(input.RowVersion));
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

    public async Task<HolidayListItem> DeleteAsync(int id, CancellationToken ct = default)
    {
        var holiday = await db.Holidays.SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw NotFoundException.For<Holiday>(id);
        db.Holidays.Remove(holiday);
        await db.SaveChangesAsync(ct);
        return new HolidayListItem(holiday.Id, holiday.Date, holiday.Name);
    }

    private async Task ApplyAsync(Holiday holiday, HolidayInput input, int? excludeId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        var date = input.Date!.Value;
        if (await db.Holidays.AnyAsync(h => h.Date == date && h.Id != excludeId, ct))
        {
            throw new DomainException($"{date:yyyy/MM/dd} はすでに登録されています。");
        }

        holiday.Date = date;
        holiday.Name = input.Name.Trim();
    }
}
