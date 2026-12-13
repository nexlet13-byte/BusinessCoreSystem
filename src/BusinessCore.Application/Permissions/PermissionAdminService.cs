using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Permissions;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Permissions;

/// <summary>権限設定の部署一覧の1行。</summary>
/// <param name="Id">部署の Id。</param>
/// <param name="Code">部署コード。</param>
/// <param name="Name">部署名。</param>
/// <param name="EmployeeCount">有効な社員の人数。</param>
public sealed record DepartmentAccessListItem(int Id, string Code, string Name, int EmployeeCount);

/// <summary>権限設定の社員一覧の1行。</summary>
/// <param name="Id">社員の Id。</param>
/// <param name="Code">社員コード。</param>
/// <param name="Name">氏名。</param>
/// <param name="DepartmentName">部署名。</param>
/// <param name="HasOverrides">個別の上書きがあるか。</param>
public sealed record EmployeeAccessListItem(int Id, string Code, string Name, string? DepartmentName, bool HasOverrides);

/// <summary>部署の権限の1行（機能ごと）。</summary>
public sealed class DepartmentAccessRow
{
    /// <summary>対象の機能。</summary>
    public PermissionFeature Feature { get; set; }

    /// <summary>照会を許可する。</summary>
    public bool View { get; set; }

    /// <summary>登録・変更を許可する。</summary>
    public bool Edit { get; set; }

    /// <summary>取消を許可する。</summary>
    public bool Cancel { get; set; }
}

/// <summary>部署の権限の入力。</summary>
public sealed class DepartmentAccessInput
{
    /// <summary>部署の Id。</summary>
    public int DepartmentId { get; set; }

    /// <summary>部署名。</summary>
    public string DepartmentName { get; set; } = string.Empty;

    /// <summary>機能ごとの権限。</summary>
    public List<DepartmentAccessRow> Rows { get; set; } = [];
}

/// <summary>社員の権限の1行。null は「部署に従う」、true は許可、false は禁止。</summary>
public sealed class EmployeeAccessRow
{
    /// <summary>対象の機能。</summary>
    public PermissionFeature Feature { get; set; }

    /// <summary>照会の上書き。</summary>
    public bool? View { get; set; }

    /// <summary>登録・変更の上書き。</summary>
    public bool? Edit { get; set; }

    /// <summary>取消の上書き。</summary>
    public bool? Cancel { get; set; }

    /// <summary>部署の権限（表示用）。</summary>
    public PermissionSet Department { get; set; }

    /// <summary>実際に使える権限（表示用）。</summary>
    public PermissionSet Effective { get; set; }
}

/// <summary>社員の権限の入力。</summary>
public sealed class EmployeeAccessInput
{
    /// <summary>社員の Id。</summary>
    public int EmployeeId { get; set; }

    /// <summary>氏名。</summary>
    public string EmployeeName { get; set; } = string.Empty;

    /// <summary>部署名。</summary>
    public string? DepartmentName { get; set; }

    /// <summary>機能ごとの上書き。</summary>
    public List<EmployeeAccessRow> Rows { get; set; } = [];
}

/// <summary>権限設定の画面の処理。部署の標準の権限と、社員ごとの上書きを読み書きする。</summary>
/// <param name="db">データベース。</param>
public sealed class PermissionAdminService(IAppDbContext db)
{
    /// <summary>有効な部署の一覧を返す。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>部署の一覧。</returns>
    public async Task<IReadOnlyList<DepartmentAccessListItem>> ListDepartmentsAsync(CancellationToken ct = default)
    {
        var counts = await db.Employees.AsNoTracking().Where(e => e.IsActive && e.DepartmentId != null)
            .GroupBy(e => e.DepartmentId!.Value).Select(g => new { Id = g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Id, x => x.Count, ct);
        var departments = await db.Departments.AsNoTracking().Where(d => d.IsActive).OrderBy(d => d.Code).ToListAsync(ct);
        return departments.Select(d => new DepartmentAccessListItem(d.Id, d.Code, d.Name, counts.GetValueOrDefault(d.Id))).ToList();
    }

    /// <summary>有効な社員の一覧を返す。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>社員の一覧。</returns>
    public async Task<IReadOnlyList<EmployeeAccessListItem>> ListEmployeesAsync(CancellationToken ct = default)
    {
        var withOverrides = await db.EmployeeAccessRules.AsNoTracking()
            .Where(r => r.CanView != null || r.CanEdit != null || r.CanCancel != null)
            .Select(r => r.EmployeeId).Distinct().ToListAsync(ct);
        var items = await (
            from e in db.Employees.AsNoTracking()
            where e.IsActive
            join d in db.Departments.AsNoTracking() on e.DepartmentId equals d.Id into ds
            from d in ds.DefaultIfEmpty()
            orderby e.Code
            select new { e.Id, e.Code, e.Name, DepartmentName = d == null ? null : d.Name }).ToListAsync(ct);
        return items.Select(i => new EmployeeAccessListItem(i.Id, i.Code, i.Name, i.DepartmentName, withOverrides.Contains(i.Id))).ToList();
    }

    /// <summary>部署の権限の入力内容を返す。</summary>
    /// <param name="id">部署の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>すべての機能の権限。</returns>
    public async Task<DepartmentAccessInput> GetDepartmentAsync(int id, CancellationToken ct = default)
    {
        var department = await db.Departments.AsNoTracking().SingleOrDefaultAsync(d => d.Id == id, ct)
            ?? throw NotFoundException.For<Domain.Masters.Department>(id);
        var rules = await db.DepartmentAccessRules.AsNoTracking().Where(r => r.DepartmentId == id).ToDictionaryAsync(r => r.Feature, ct);
        return new DepartmentAccessInput
        {
            DepartmentId = id,
            DepartmentName = department.Name,
            Rows = PermissionFeatures.All.Select(f =>
            {
                var set = rules.TryGetValue(f, out var r) ? r.ToSet() : PermissionSet.None;
                return new DepartmentAccessRow { Feature = f, View = set.View, Edit = set.Edit, Cancel = set.Cancel };
            }).ToList(),
        };
    }

    /// <summary>部署の権限を保存する。</summary>
    /// <param name="id">部署の Id。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task SaveDepartmentAsync(int id, DepartmentAccessInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!await db.Departments.AnyAsync(d => d.Id == id, ct))
        {
            throw NotFoundException.For<Domain.Masters.Department>(id);
        }

        var posted = input.Rows.GroupBy(r => r.Feature).ToDictionary(g => g.Key, g => g.Last());
        EnsureComplete(posted.Keys);
        var rules = await db.DepartmentAccessRules.Where(r => r.DepartmentId == id).ToDictionaryAsync(r => r.Feature, ct);
        foreach (var feature in PermissionFeatures.All)
        {
            var row = posted[feature];
            var set = new PermissionSet(row.View, row.Edit, row.Cancel);
            PermissionResolver.ValidateDepartment(feature, set);
            set = set.Normalize(feature);
            if (!rules.TryGetValue(feature, out var rule))
            {
                rule = new DepartmentAccessRule { DepartmentId = id, Feature = feature };
                db.DepartmentAccessRules.Add(rule);
            }

            (rule.CanView, rule.CanEdit, rule.CanCancel) = (set.View, set.Edit, set.Cancel);
        }

        await SaveAsync(ct);
    }

    /// <summary>社員の権限の入力内容を返す。</summary>
    /// <param name="id">社員の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>すべての機能の上書きと、実際に使える権限。</returns>
    public async Task<EmployeeAccessInput> GetEmployeeAsync(int id, CancellationToken ct = default)
    {
        var employee = await db.Employees.AsNoTracking().SingleOrDefaultAsync(e => e.Id == id, ct)
            ?? throw NotFoundException.For<Domain.Masters.Employee>(id);
        var departmentName = employee.DepartmentId is { } departmentId
            ? await db.Departments.AsNoTracking().Where(d => d.Id == departmentId).Select(d => d.Name).FirstOrDefaultAsync(ct)
            : null;
        var departmentRules = employee.DepartmentId is { } did
            ? await db.DepartmentAccessRules.AsNoTracking().Where(r => r.DepartmentId == did).ToDictionaryAsync(r => r.Feature, ct)
            : [];
        var overrides = await db.EmployeeAccessRules.AsNoTracking().Where(r => r.EmployeeId == id).ToDictionaryAsync(r => r.Feature, ct);

        return new EmployeeAccessInput
        {
            EmployeeId = id,
            EmployeeName = employee.Name,
            DepartmentName = departmentName,
            Rows = PermissionFeatures.All.Select(f =>
            {
                PermissionSet? department = departmentRules.TryGetValue(f, out var d) ? d.ToSet() : null;
                var over = overrides.TryGetValue(f, out var o) ? o.ToOverride() : default;
                return new EmployeeAccessRow
                {
                    Feature = f,
                    View = over.View,
                    Edit = over.Edit,
                    Cancel = over.Cancel,
                    Department = (department ?? PermissionSet.None).Normalize(f),
                    Effective = PermissionResolver.Resolve(f, department, over),
                };
            }).ToList(),
        };
    }

    /// <summary>社員の上書きを保存する。「部署に従う」だけの機能は、行を持たない。</summary>
    /// <param name="id">社員の Id。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task SaveEmployeeAsync(int id, EmployeeAccessInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var employee = await db.Employees.AsNoTracking().SingleOrDefaultAsync(e => e.Id == id, ct)
            ?? throw NotFoundException.For<Domain.Masters.Employee>(id);
        var posted = input.Rows.GroupBy(r => r.Feature).ToDictionary(g => g.Key, g => g.Last());
        EnsureComplete(posted.Keys);
        var rules = await db.EmployeeAccessRules.Where(r => r.EmployeeId == id).ToDictionaryAsync(r => r.Feature, ct);

        foreach (var feature in PermissionFeatures.All)
        {
            var row = posted[feature];
            var over = new PermissionOverride(row.View, row.Edit, row.Cancel);
            PermissionResolver.ValidateEmployee(feature, over);

            rules.TryGetValue(feature, out var rule);
            if (over.IsEmpty)
            {
                if (rule is not null)
                {
                    db.EmployeeAccessRules.Remove(rule);
                }

                continue;
            }

            if (rule is null)
            {
                rule = new EmployeeAccessRule { EmployeeId = id, Feature = feature };
                db.EmployeeAccessRules.Add(rule);
            }

            (rule.CanView, rule.CanEdit, rule.CanCancel) = (over.View, over.Edit, over.Cancel);
        }

        await SaveAsync(ct);
    }

    /// <summary>すべての機能の行がそろっていない送信は受け付けない（足りない機能が、黙って消えるのを防ぐ）。</summary>
    /// <param name="posted">送信された機能。</param>
    private static void EnsureComplete(IEnumerable<PermissionFeature> posted)
    {
        if (!PermissionFeatures.All.All(posted.ToHashSet().Contains))
        {
            throw new DomainException("すべての機能の設定がそろっていません。画面を開き直して、もう一度保存してください。");
        }
    }

    /// <summary>権限の変更を保存し、同時更新は競合として扱う。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException || ex.InnerException?.Message.Contains("IX_", StringComparison.Ordinal) == true)
        {
            throw new ConcurrencyException();
        }
    }
}
