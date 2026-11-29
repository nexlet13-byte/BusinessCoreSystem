using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDepartmentsAndEmployees : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "DepartmentId",
                table: "SalesOrders",
                type: "int",
                nullable: true,
                comment: "受注した時点の担当者の部署");

            migrationBuilder.AddColumn<int>(
                name: "StaffEmployeeId",
                table: "SalesOrders",
                type: "int",
                nullable: true,
                comment: "担当者");

            migrationBuilder.CreateTable(
                name: "Departments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    Code = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Departments", x => x.Id);
                },
                comment: "部署マスタ");

            migrationBuilder.CreateTable(
                name: "Employees",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    NameKana = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    DepartmentId = table.Column<int>(type: "int", nullable: true),
                    UserName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true, comment: "ログインユーザー名"),
                    SealImageId = table.Column<int>(type: "int", nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Employees", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Employees_Departments_DepartmentId",
                        column: x => x.DepartmentId,
                        principalTable: "Departments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Employees_SealImages_SealImageId",
                        column: x => x.SealImageId,
                        principalTable: "SealImages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                },
                comment: "社員マスタ");

            // Move order staff and registered staff seals to employees before removing the old column and table.
            migrationBuilder.Sql(
                """
                INSERT INTO Employees (Code, Name, UserName, SealImageId, IsActive, CreatedAt, CreatedBy)
                SELECT 'M' + RIGHT('00' + CAST(ROW_NUMBER() OVER (ORDER BY n.UserName) AS varchar(10)), 3),
                       LEFT(COALESCE(a.DisplayName, n.UserName), 50), n.UserName, s.SealImageId, 1, SYSUTCDATETIME(), N'migration'
                FROM (SELECT StaffUserName AS UserName FROM SalesOrders WHERE StaffUserName IS NOT NULL
                      UNION
                      SELECT UserName FROM StaffSeals) AS n
                LEFT JOIN AspNetUsers AS a ON a.UserName = n.UserName
                LEFT JOIN StaffSeals AS s ON s.UserName = n.UserName;
                """);

            // A column added in this migration is not visible within the same batch.
            migrationBuilder.Sql(
                "EXEC(N'UPDATE o SET StaffEmployeeId = e.Id FROM SalesOrders AS o INNER JOIN Employees AS e ON e.UserName = o.StaffUserName;');");

            migrationBuilder.DropTable(
                name: "StaffSeals");

            migrationBuilder.DropColumn(
                name: "StaffUserName",
                table: "SalesOrders");

            migrationBuilder.CreateIndex(
                name: "IX_SalesOrders_DepartmentId",
                table: "SalesOrders",
                column: "DepartmentId");

            migrationBuilder.CreateIndex(
                name: "IX_SalesOrders_StaffEmployeeId",
                table: "SalesOrders",
                column: "StaffEmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_Departments_Code",
                table: "Departments",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Employees_Code",
                table: "Employees",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Employees_DepartmentId",
                table: "Employees",
                column: "DepartmentId");

            migrationBuilder.CreateIndex(
                name: "IX_Employees_SealImageId",
                table: "Employees",
                column: "SealImageId");

            migrationBuilder.CreateIndex(
                name: "IX_Employees_UserName",
                table: "Employees",
                column: "UserName",
                unique: true,
                filter: "[UserName] IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_SalesOrders_Departments_DepartmentId",
                table: "SalesOrders",
                column: "DepartmentId",
                principalTable: "Departments",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SalesOrders_Employees_StaffEmployeeId",
                table: "SalesOrders",
                column: "StaffEmployeeId",
                principalTable: "Employees",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_SalesOrders_Departments_DepartmentId",
                table: "SalesOrders");

            migrationBuilder.DropForeignKey(
                name: "FK_SalesOrders_Employees_StaffEmployeeId",
                table: "SalesOrders");

            migrationBuilder.DropTable(
                name: "Employees");

            migrationBuilder.DropTable(
                name: "Departments");

            migrationBuilder.DropIndex(
                name: "IX_SalesOrders_DepartmentId",
                table: "SalesOrders");

            migrationBuilder.DropIndex(
                name: "IX_SalesOrders_StaffEmployeeId",
                table: "SalesOrders");

            migrationBuilder.DropColumn(
                name: "DepartmentId",
                table: "SalesOrders");

            migrationBuilder.DropColumn(
                name: "StaffEmployeeId",
                table: "SalesOrders");

            migrationBuilder.AddColumn<string>(
                name: "StaffUserName",
                table: "SalesOrders",
                type: "nvarchar(256)",
                maxLength: 256,
                nullable: true,
                comment: "担当者");

            migrationBuilder.CreateTable(
                name: "StaffSeals",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    SealImageId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    UserName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StaffSeals", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StaffSeals_SealImages_SealImageId",
                        column: x => x.SealImageId,
                        principalTable: "SealImages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                },
                comment: "担当者印");

            migrationBuilder.CreateIndex(
                name: "IX_StaffSeals_SealImageId",
                table: "StaffSeals",
                column: "SealImageId");

            migrationBuilder.CreateIndex(
                name: "IX_StaffSeals_UserName",
                table: "StaffSeals",
                column: "UserName",
                unique: true);
        }
    }
}
