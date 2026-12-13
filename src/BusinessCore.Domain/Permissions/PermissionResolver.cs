using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Permissions;

/// <summary>部署の権限と社員の上書きから、社員が実際に使える権限を決める。</summary>
public static class PermissionResolver
{
    /// <summary>
    /// 操作ごとに、社員の上書き（許可・禁止）があればそれ、なければ部署の権限を使う。照会を禁止した機能は、まるごと使えない。
    /// 最後に、登録・変更か取消があれば照会も許可にする。
    /// </summary>
    /// <param name="feature">対象の機能。</param>
    /// <param name="department">部署の権限（未設定は null）。</param>
    /// <param name="employee">社員の上書き（未設定は null）。</param>
    /// <returns>実際に使える権限。</returns>
    public static PermissionSet Resolve(PermissionFeature feature, PermissionSet? department, PermissionOverride? employee)
    {
        var baseSet = department ?? PermissionSet.None;
        var over = employee ?? default;

        // 照会の禁止は、部署の権限があとから変わっても、その機能をまるごと使えなくする。
        if (over.View == false)
        {
            return PermissionSet.None;
        }

        return new PermissionSet(
            over.View ?? baseSet.View,
            over.Edit ?? baseSet.Edit,
            over.Cancel ?? baseSet.Cancel).Normalize(feature);
    }

    /// <summary>すべての機能の権限を決める。管理者は <see cref="Full"/> を使う。</summary>
    /// <param name="department">機能ごとの部署の権限。</param>
    /// <param name="employee">機能ごとの社員の上書き。</param>
    /// <returns>機能ごとの実際に使える権限。</returns>
    public static IReadOnlyDictionary<PermissionFeature, PermissionSet> ResolveAll(
        IReadOnlyDictionary<PermissionFeature, PermissionSet> department,
        IReadOnlyDictionary<PermissionFeature, PermissionOverride> employee)
    {
        ArgumentNullException.ThrowIfNull(department);
        ArgumentNullException.ThrowIfNull(employee);
        return PermissionFeatures.All.ToDictionary(
            f => f,
            f => Resolve(
                f,
                department.TryGetValue(f, out var d) ? d : null,
                employee.TryGetValue(f, out var e) ? e : null));
    }

    /// <summary>管理者：すべての機能で、設定できる操作をすべて許可する。</summary>
    /// <returns> 機能ごとの権限。</returns>
    public static IReadOnlyDictionary<PermissionFeature, PermissionSet> Full()
        => PermissionFeatures.All.ToDictionary(f => f, f => PermissionSet.Full.Normalize(f));

    /// <summary>部署の設定を確認する（設定できない操作が入っていないか）。</summary>
    /// <param name="feature">対象の機能。</param>
    /// <param name="set">部署の権限。</param>
    public static void ValidateDepartment(PermissionFeature feature, PermissionSet set)
    {
        if ((set.Edit && !PermissionFeatures.Supports(feature, PermissionLevel.Edit))
            || (set.Cancel && !PermissionFeatures.Supports(feature, PermissionLevel.Cancel)))
        {
            throw new DomainException($"「{PermissionFeatures.Label(feature)}」には設定できない操作が含まれています。");
        }
    }

    /// <summary>
    /// 社員の上書きを確認する。照会を禁止しながら、登録・変更か取消が使える設定は矛盾するので受け付けない。
    /// </summary>
    /// <param name="feature">対象の機能。</param>
    /// <param name="employee">社員の上書き。</param>
    public static void ValidateEmployee(PermissionFeature feature, PermissionOverride employee)
    {
        if ((employee.Edit == true && !PermissionFeatures.Supports(feature, PermissionLevel.Edit))
            || (employee.Cancel == true && !PermissionFeatures.Supports(feature, PermissionLevel.Cancel)))
        {
            throw new DomainException($"「{PermissionFeatures.Label(feature)}」には設定できない操作が含まれています。");
        }

        if (employee.View == false)
        {
            // 照会の禁止が優先されるので、部署から受け継ぐ分は問わない。明示した許可だけを矛盾として扱う。
            if (employee.Edit == true || employee.Cancel == true)
            {
                throw new DomainException(
                    $"「{PermissionFeatures.Label(feature)}」：照会を禁止すると、登録・変更と取消も使えません。登録・変更と取消の許可は外してください。");
            }
        }
    }
}
