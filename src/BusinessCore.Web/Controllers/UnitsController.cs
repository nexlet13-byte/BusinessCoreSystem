using BusinessCore.Application.Common;
using BusinessCore.Application.Masters.CodeMasters;
using BusinessCore.Domain.Masters;

namespace BusinessCore.Web.Controllers;

/// <summary>単位マスタ。登録・変更は営業と管理者。</summary>
public sealed class UnitsController(CodeMasterService<UnitOfMeasure> service) : CodeMasterController<UnitOfMeasure>(service)
{
    protected override string Label => "単位";

    protected override int NameMaxLength => UnitOfMeasure.NameMaxLength;

    protected override string LookupName => "unit";

    protected override IReadOnlyList<string> EditRoles => [Roles.Sales, Roles.Admin];
}
