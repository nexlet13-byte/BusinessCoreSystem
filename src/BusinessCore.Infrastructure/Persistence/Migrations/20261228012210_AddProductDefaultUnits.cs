using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddProductDefaultUnits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PrimaryUnitId",
                table: "Products",
                type: "int",
                nullable: true,
                comment: "主要単位（単位マスタの Id。受注・売上の入力で最初に選ばれる単位。空なら基準単位）");

            migrationBuilder.AddColumn<int>(
                name: "StockUnitId",
                table: "Products",
                type: "int",
                nullable: true,
                comment: "在庫単位（単位マスタの Id。在庫一覧・受払簿で最初に見る単位。空なら基準単位）");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PrimaryUnitId",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "StockUnitId",
                table: "Products");
        }
    }
}
