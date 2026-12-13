using BusinessCore.Application.Masters;
using BusinessCore.Application.Masters.CodeMasters;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Permissions;
using BusinessCore.Web.Infrastructure;

namespace BusinessCore.Web.Controllers;

/// <summary>単位マスタ。</summary>
[RequirePermission(PermissionFeature.Units, PermissionLevel.View)]
public sealed class UnitsController(CodeMasterService<UnitOfMeasure> service, ActivationService activation) : CodeMasterController<UnitOfMeasure>(service, activation)
{
    /// <inheritdoc/>
    protected override string Label => "単位";

    /// <inheritdoc/>
    protected override int NameMaxLength => UnitOfMeasure.NameMaxLength;

    /// <inheritdoc/>
    protected override string LookupName => "unit";

    /// <inheritdoc/>
    protected override PermissionFeature Feature => PermissionFeature.Units;
}
