using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCompanyMasterAndSeals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "StaffUserName",
                table: "SalesOrders",
                type: "nvarchar(256)",
                maxLength: 256,
                nullable: true,
                comment: "担当者");

            migrationBuilder.AddColumn<int>(
                name: "SealLayout",
                table: "Customers",
                type: "int",
                nullable: true,
                comment: "帳票の印影（null=会社の設定）");

            migrationBuilder.AddColumn<string>(
                name: "Address2",
                table: "CompanyProfiles",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Email",
                table: "CompanyProfiles",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Fax",
                table: "CompanyProfiles",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FiscalClosingMonth",
                table: "CompanyProfiles",
                type: "int",
                nullable: false,
                defaultValue: 3,
                comment: "決算月");

            migrationBuilder.AddColumn<string>(
                name: "NameKana",
                table: "CompanyProfiles",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RepresentativeName",
                table: "CompanyProfiles",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RepresentativeTitle",
                table: "CompanyProfiles",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SealImageId",
                table: "CompanyProfiles",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SealLayout",
                table: "CompanyProfiles",
                type: "int",
                nullable: false,
                defaultValue: 1,
                comment: "帳票の印影（1=社印のみ、2=社印と担当者印）");

            migrationBuilder.CreateTable(
                name: "SealImages",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ContentType = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Content = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SealImages", x => x.Id);
                },
                comment: "電子印の画像");

            migrationBuilder.CreateTable(
                name: "StaffSeals",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    SealImageId = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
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
                name: "IX_CompanyProfiles_SealImageId",
                table: "CompanyProfiles",
                column: "SealImageId");

            migrationBuilder.CreateIndex(
                name: "IX_StaffSeals_SealImageId",
                table: "StaffSeals",
                column: "SealImageId");

            migrationBuilder.CreateIndex(
                name: "IX_StaffSeals_UserName",
                table: "StaffSeals",
                column: "UserName",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_CompanyProfiles_SealImages_SealImageId",
                table: "CompanyProfiles",
                column: "SealImageId",
                principalTable: "SealImages",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CompanyProfiles_SealImages_SealImageId",
                table: "CompanyProfiles");

            migrationBuilder.DropTable(
                name: "StaffSeals");

            migrationBuilder.DropTable(
                name: "SealImages");

            migrationBuilder.DropIndex(
                name: "IX_CompanyProfiles_SealImageId",
                table: "CompanyProfiles");

            migrationBuilder.DropColumn(
                name: "StaffUserName",
                table: "SalesOrders");

            migrationBuilder.DropColumn(
                name: "SealLayout",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "Address2",
                table: "CompanyProfiles");

            migrationBuilder.DropColumn(
                name: "Email",
                table: "CompanyProfiles");

            migrationBuilder.DropColumn(
                name: "Fax",
                table: "CompanyProfiles");

            migrationBuilder.DropColumn(
                name: "FiscalClosingMonth",
                table: "CompanyProfiles");

            migrationBuilder.DropColumn(
                name: "NameKana",
                table: "CompanyProfiles");

            migrationBuilder.DropColumn(
                name: "RepresentativeName",
                table: "CompanyProfiles");

            migrationBuilder.DropColumn(
                name: "RepresentativeTitle",
                table: "CompanyProfiles");

            migrationBuilder.DropColumn(
                name: "SealImageId",
                table: "CompanyProfiles");

            migrationBuilder.DropColumn(
                name: "SealLayout",
                table: "CompanyProfiles");
        }
    }
}
