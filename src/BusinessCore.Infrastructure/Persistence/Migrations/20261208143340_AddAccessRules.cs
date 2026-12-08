using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAccessRules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DepartmentAccessRules",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DepartmentId = table.Column<int>(type: "int", nullable: false),
                    Feature = table.Column<int>(type: "int", nullable: false, comment: "機能（1=得意先・納入先、2=商品、3=単位・区分、4=部署・社員、5=休日、6=会社、7=受注、8=出荷・売上、9=請求、10=入金、11=仕訳・元帳、12=勘定科目、13=権限設定）"),
                    CanView = table.Column<bool>(type: "bit", nullable: false, comment: "照会できる"),
                    CanEdit = table.Column<bool>(type: "bit", nullable: false, comment: "登録・変更できる"),
                    CanCancel = table.Column<bool>(type: "bit", nullable: false, comment: "取消（無効・削除・赤伝）できる"),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DepartmentAccessRules", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DepartmentAccessRules_Departments_DepartmentId",
                        column: x => x.DepartmentId,
                        principalTable: "Departments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                },
                comment: "部署の標準の権限（機能ごと）");

            migrationBuilder.CreateTable(
                name: "EmployeeAccessRules",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    EmployeeId = table.Column<int>(type: "int", nullable: false),
                    Feature = table.Column<int>(type: "int", nullable: false, comment: "機能（DepartmentAccessRules と同じ）"),
                    CanView = table.Column<bool>(type: "bit", nullable: true, comment: "照会：空は部署に従う、1は許可、0は禁止"),
                    CanEdit = table.Column<bool>(type: "bit", nullable: true, comment: "登録・変更：空は部署に従う、1は許可、0は禁止"),
                    CanCancel = table.Column<bool>(type: "bit", nullable: true, comment: "取消：空は部署に従う、1は許可、0は禁止"),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmployeeAccessRules", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EmployeeAccessRules_Employees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                },
                comment: "社員の権限の上書き（機能ごと）");

            migrationBuilder.CreateIndex(
                name: "IX_DepartmentAccessRules_DepartmentId_Feature",
                table: "DepartmentAccessRules",
                columns: new[] { "DepartmentId", "Feature" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeAccessRules_EmployeeId_Feature",
                table: "EmployeeAccessRules",
                columns: new[] { "EmployeeId", "Feature" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DepartmentAccessRules");

            migrationBuilder.DropTable(
                name: "EmployeeAccessRules");
        }
    }
}
