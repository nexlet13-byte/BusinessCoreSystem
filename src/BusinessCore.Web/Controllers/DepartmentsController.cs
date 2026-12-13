using BusinessCore.Application.Masters;
using BusinessCore.Application.Masters.CodeMasters;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Permissions;
using BusinessCore.Web.Infrastructure;

namespace BusinessCore.Web.Controllers;

/// <summary>部署マスタ。</summary>
[RequirePermission(PermissionFeature.OrganizationMasters, PermissionLevel.View)]
public sealed class DepartmentsController(CodeMasterService<Department> service, ActivationService activation) : CodeMasterController<Department>(service, activation)
{
    /// <inheritdoc/>
    protected override string Label => "部署";

    /// <inheritdoc/>
    protected override int NameMaxLength => Department.NameMaxLength;

    /// <inheritdoc/>
    protected override string LookupName => "department";

    /// <inheritdoc/>
    protected override PermissionFeature Feature => PermissionFeature.OrganizationMasters;
}
