using BusinessCore.Application.Abstractions;
using BusinessCore.Domain.Permissions;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Permissions;

/// <summary>ログインユーザーが使える権限。</summary>
/// <param name="sets">機能ごとの権限。</param>
/// <param name="departmentName">社員の部署名。</param>
public sealed class UserPermissions(IReadOnlyDictionary<PermissionFeature, PermissionSet> sets, string? departmentName)
{
    /// <summary>何も使えない（未ログイン、社員に紐づかないユーザー）。</summary>
    public static UserPermissions Nothing { get; } = new(new Dictionary<PermissionFeature, PermissionSet>(), null);

    /// <summary>社員の部署名。管理者や、社員に紐づかないユーザーは null。</summary>
    public string? DepartmentName { get; } = departmentName;

    /// <summary>指定した機能の権限を返す。</summary>
    /// <param name="feature">機能。</param>
    /// <returns>権限。</returns>
    public PermissionSet Of(PermissionFeature feature) => sets.GetValueOrDefault(feature);

    /// <summary>指定した操作ができるかを返す。</summary>
    /// <param name="feature">機能。</param>
    /// <param name="level">操作。</param>
    /// <returns>できるなら true。</returns>
    public bool Can(PermissionFeature feature, PermissionLevel level) => Of(feature).Allows(level);
}

/// <summary>
/// ログインユーザーの権限を、リクエストごとに1回だけ読んで決める。ログイン時には固定しないので、設定の変更がすぐ効く。
/// 管理者は、設定に関係なくすべての権限を持つ。
/// </summary>
/// <param name="db">データベース。</param>
/// <param name="currentUser">ログイン中のユーザー。</param>
public sealed class PermissionService(IAppDbContext db, ICurrentUser currentUser)
{
    private UserPermissions? _cached;

    /// <summary>ログインユーザーの権限を返す。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>権限。</returns>
    public async Task<UserPermissions> GetAsync(CancellationToken ct = default)
    {
        if (_cached is { } cached)
        {
            return cached;
        }

        return _cached = await LoadAsync(ct);
    }

    /// <summary>指定した操作ができるかを返す。</summary>
    /// <param name="feature">機能。</param>
    /// <param name="level">操作。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>できるなら true。</returns>
    public async Task<bool> CanAsync(PermissionFeature feature, PermissionLevel level, CancellationToken ct = default)
        => (await GetAsync(ct)).Can(feature, level);

    /// <summary>ログインユーザーの権限を読み込む。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>権限。</returns>
    private async Task<UserPermissions> LoadAsync(CancellationToken ct)
    {
        // API トークンの連携用アカウントは、社員とは別に、トークン自身が持つ権限だけを使う（管理者にはならない）。
        if (currentUser.ApiClientId is { } apiClientId)
        {
            var granted = await db.ApiClientAccessRules.AsNoTracking().Where(r => r.ApiClientId == apiClientId).ToListAsync(ct);
            // トークンに付けられる機能だけを採用する（権限設定の機能は、DB に行があっても効かせない）。
            var byFeature = granted.Where(r => Integration.ApiClientService.Features.Contains(r.Feature))
                .ToDictionary(r => r.Feature, r => r.ToSet().Normalize(r.Feature));
            return new UserPermissions(PermissionFeatures.All.ToDictionary(f => f, f => byFeature.GetValueOrDefault(f)), null);
        }

        var employee = await db.Employees.AsNoTracking()
            .Where(e => e.UserName == currentUser.UserName && e.IsActive)
            .Select(e => new { e.Id, e.DepartmentId })
            .FirstOrDefaultAsync(ct);
        var departmentName = employee?.DepartmentId is { } id
            ? await db.Departments.AsNoTracking().Where(d => d.Id == id).Select(d => d.Name).FirstOrDefaultAsync(ct)
            : null;

        if (currentUser.IsAdministrator)
        {
            return new UserPermissions(PermissionResolver.Full(), departmentName);
        }

        if (employee is null)
        {
            return UserPermissions.Nothing;
        }

        // 無効な部署の権限は効かない（部署を無効にしたあとで、社員を有効に戻した場合など）。
        var departmentActive = employee.DepartmentId is { } activeId
            && await db.Departments.AsNoTracking().AnyAsync(d => d.Id == activeId && d.IsActive, ct);
        var department = departmentActive && employee.DepartmentId is { } departmentId
            ? await db.DepartmentAccessRules.AsNoTracking().Where(r => r.DepartmentId == departmentId).ToListAsync(ct)
            : [];
        var overrides = await db.EmployeeAccessRules.AsNoTracking().Where(r => r.EmployeeId == employee.Id).ToListAsync(ct);

        return new UserPermissions(
            PermissionResolver.ResolveAll(
                department.ToDictionary(r => r.Feature, r => r.ToSet()),
                overrides.ToDictionary(r => r.Feature, r => r.ToOverride())),
            departmentName);
    }
}
