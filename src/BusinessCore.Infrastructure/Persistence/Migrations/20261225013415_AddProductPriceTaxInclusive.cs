using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddProductPriceTaxInclusive : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<decimal>(
                name: "UnitPrice",
                table: "ProductUnits",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: true,
                comment: "この単位の単価（商品の IsPriceTaxInclusive と同じ基準）。空なら基準単価×換算数量",
                oldClrType: typeof(decimal),
                oldType: "decimal(18,3)",
                oldPrecision: 18,
                oldScale: 3,
                oldNullable: true,
                oldComment: "この単位の単価（税抜）。空なら基準単価×換算数量");

            migrationBuilder.AlterColumn<decimal>(
                name: "UnitPrice",
                table: "Products",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                comment: "標準販売単価（IsPriceTaxInclusive が true なら税込）",
                oldClrType: typeof(decimal),
                oldType: "decimal(18,3)",
                oldPrecision: 18,
                oldScale: 3,
                oldComment: "標準販売単価（税抜）");

            migrationBuilder.AddColumn<bool>(
                name: "IsPriceTaxInclusive",
                table: "Products",
                type: "bit",
                nullable: false,
                defaultValue: false,
                comment: "単価（標準単価と販売単位ごとの単価）が税込か。標準・軽減の商品だけ true にできる");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsPriceTaxInclusive",
                table: "Products");

            migrationBuilder.AlterColumn<decimal>(
                name: "UnitPrice",
                table: "ProductUnits",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: true,
                comment: "この単位の単価（税抜）。空なら基準単価×換算数量",
                oldClrType: typeof(decimal),
                oldType: "decimal(18,3)",
                oldPrecision: 18,
                oldScale: 3,
                oldNullable: true,
                oldComment: "この単位の単価（商品の IsPriceTaxInclusive と同じ基準）。空なら基準単価×換算数量");

            migrationBuilder.AlterColumn<decimal>(
                name: "UnitPrice",
                table: "Products",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                comment: "標準販売単価（税抜）",
                oldClrType: typeof(decimal),
                oldType: "decimal(18,3)",
                oldPrecision: 18,
                oldScale: 3,
                oldComment: "標準販売単価（IsPriceTaxInclusive が true なら税込）");
        }
    }
}
