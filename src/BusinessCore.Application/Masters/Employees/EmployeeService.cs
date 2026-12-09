using System.ComponentModel.DataAnnotations;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Lookup;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Masters.Employees;

/// <summary>社員の登録・更新の入力。</summary>
public sealed class EmployeeInput
{
    [Display(Name = "社員コード")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [StringLength(10, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    [RegularExpression("^[A-Za-z0-9-]+$", ErrorMessage = "{0}は半角英数字とハイフンで入力してください。")]
    public string Code { get; set; } = string.Empty;

    [Display(Name = "氏名")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [StringLength(50, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string Name { get; set; } = string.Empty;

    [Display(Name = "氏名カナ")]
    [StringLength(50, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? NameKana { get; set; }

    [Display(Name = "部署")]
    public int? DepartmentId { get; set; }

    [Display(Name = "ログインユーザー")]
    public string? UserName { get; set; }

    public string? RowVersion { get; set; }
}

public sealed record EmployeeListItem(int Id, string Code, string Name, string? DepartmentName, string? UserName, bool IsActive);

/// <summary>社員マスタの管理。</summary>
public sealed class EmployeeService(IAppDbContext db, IUserDirectory users)
{
    public Task<PagedResult<EmployeeListItem>> SearchAsync(
        string? keyword, bool includeInactive, int page, CancellationToken ct = default)
    {
        var employees = db.Employees.AsNoTracking().Where(e => includeInactive || e.IsActive);
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var k = keyword.Trim();
            var code = MasterLookupService.NormalizeCode(keyword);
            employees = employees.Where(e => e.Code.Contains(code) || e.Name.Contains(k) || (e.NameKana != null && e.NameKana.Contains(k)));
        }

        return (
            from e in employees
            join d in db.Departments on e.DepartmentId equals (int?)d.Id into ds
            from d in ds.DefaultIfEmpty()
            orderby e.Code
            select new EmployeeListItem(e.Id, e.Code, e.Name, d == null ? null : d.Name, e.UserName, e.IsActive))
            .ToPagedResultAsync(page, cancellationToken: ct);
    }

    public Task<IReadOnlyList<UserOption>> UserOptionsAsync(CancellationToken ct = default) => users.ListAsync(ct);

    /// <summary>その社員が、指定したログインユーザー自身の社員レコードか。</summary>
    public Task<bool> IsLinkedToAsync(int id, string userName, CancellationToken ct = default)
        => db.Employees.AsNoTracking().AnyAsync(e => e.Id == id && e.UserName == userName, ct);

    public async Task<EmployeeInput> GetForEditAsync(int id, CancellationToken ct = default)
    {
        var e = await db.Employees.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw NotFoundException.For<Employee>(id);
        return new EmployeeInput
        {
            Code = e.Code, Name = e.Name, NameKana = e.NameKana, DepartmentId = e.DepartmentId, UserName = e.UserName,
            RowVersion = Convert.ToBase64String(e.RowVersion),
        };
    }

    public async Task<int> CreateAsync(EmployeeInput input, CancellationToken ct = default)
    {
        var employee = new Employee();
        await ApplyAsync(employee, input, excludeId: null, ct);
        db.Employees.Add(employee);
        await db.SaveChangesAsync(ct);
        return employee.Id;
    }

    public async Task UpdateAsync(int id, EmployeeInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var employee = await db.Employees.SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw NotFoundException.For<Employee>(id);
        await ApplyAsync(employee, input, id, ct);
        if (input.RowVersion is not null)
        {
            db.SetOriginalRowVersion(employee, Convert.FromBase64String(input.RowVersion));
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

    private async Task ApplyAsync(Employee employee, EmployeeInput input, int? excludeId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        var code = MasterLookupService.NormalizeCode(input.Code);
        if (await db.Employees.AnyAsync(e => e.Code == code && e.Id != excludeId, ct))
        {
            throw new DomainException($"社員コード「{code}」はすでに使われています。");
        }

        // 無効な部署は新しく選べない（所属したままなのはよい）。
        if (input.DepartmentId is { } departmentId
            && !await db.Departments.AnyAsync(d => d.Id == departmentId && (d.IsActive || d.Id == employee.DepartmentId), ct))
        {
            throw new DomainException("選択した部署は使えません。");
        }

        var userName = string.IsNullOrWhiteSpace(input.UserName) ? null : input.UserName;
        if (userName is not null)
        {
            if ((await users.ListAsync(ct)).All(u => u.UserName != userName))
            {
                throw new DomainException("選択したログインユーザーは存在しません。");
            }

            if (await db.Employees.AnyAsync(e => e.UserName == userName && e.Id != excludeId, ct))
            {
                throw new DomainException("そのログインユーザーは、ほかの社員に紐づいています。");
            }
        }

        employee.Code = code;
        employee.Name = input.Name.Trim();
        employee.NameKana = string.IsNullOrWhiteSpace(input.NameKana) ? null : input.NameKana.Trim();
        employee.DepartmentId = input.DepartmentId;
        employee.UserName = userName;
    }
}
