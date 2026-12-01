using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddLineCategories : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "ProductId",
                table: "SalesSlipLines",
                type: "int",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int");

            migrationBuilder.AddColumn<int>(
                name: "Behavior",
                table: "SalesSlipLines",
                type: "int",
                nullable: false,
                defaultValue: 1,
                comment: "区分の扱い（1=通常、2=値引き、3=サンプル、4=送料・手数料、5=諸口）");

            migrationBuilder.AddColumn<string>(
                name: "CategoryName",
                table: "SalesSlipLines",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "受注",
                comment: "区分名");

            migrationBuilder.AlterColumn<int>(
                name: "ProductId",
                table: "SalesOrderLines",
                type: "int",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int");

            migrationBuilder.AddColumn<int>(
                name: "Behavior",
                table: "SalesOrderLines",
                type: "int",
                nullable: false,
                defaultValue: 1,
                comment: "区分の扱い（1=通常、2=値引き、3=サンプル、4=送料・手数料、5=諸口）");

            migrationBuilder.AddColumn<string>(
                name: "CategoryName",
                table: "SalesOrderLines",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "受注",
                comment: "区分名（受注時点）");

            migrationBuilder.AddColumn<decimal>(
                name: "LostQuantity",
                table: "SalesOrderLines",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m,
                comment: "失注にした数量");

            migrationBuilder.CreateTable(
                name: "LineCategories",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SlipKind = table.Column<int>(type: "int", nullable: false, comment: "伝票（1=受注、2=売上）"),
                    Code = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Behavior = table.Column<int>(type: "int", nullable: false, comment: "扱い（1=通常、2=値引き、3=サンプル、4=送料・手数料、5=諸口）"),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LineCategories", x => x.Id);
                },
                comment: "明細の区分マスタ");

            migrationBuilder.CreateIndex(
                name: "IX_LineCategories_SlipKind_Code",
                table: "LineCategories",
                columns: new[] { "SlipKind", "Code" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LineCategories");

            migrationBuilder.DropColumn(
                name: "Behavior",
                table: "SalesSlipLines");

            migrationBuilder.DropColumn(
                name: "CategoryName",
                table: "SalesSlipLines");

            migrationBuilder.DropColumn(
                name: "Behavior",
                table: "SalesOrderLines");

            migrationBuilder.DropColumn(
                name: "CategoryName",
                table: "SalesOrderLines");

            migrationBuilder.DropColumn(
                name: "LostQuantity",
                table: "SalesOrderLines");

            migrationBuilder.AlterColumn<int>(
                name: "ProductId",
                table: "SalesSlipLines",
                type: "int",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "ProductId",
                table: "SalesOrderLines",
                type: "int",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);
        }
    }
}
