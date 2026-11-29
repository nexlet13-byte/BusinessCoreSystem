using BusinessCore.Application.Common;
using BusinessCore.Application.Masters.CodeMasters;
using BusinessCore.Domain.Masters;

namespace BusinessCore.Web.Controllers;

/// <summary>部署マスタ。登録・変更は管理者。</summary>
public sealed class DepartmentsController(CodeMasterService<Department> service) : CodeMasterController<Department>(service)
{
    protected override string Label => "部署";

    protected override int NameMaxLength => Department.NameMaxLength;

    protected override string LookupName => "department";

    protected override IReadOnlyList<string> EditRoles => [Roles.Admin];
}
