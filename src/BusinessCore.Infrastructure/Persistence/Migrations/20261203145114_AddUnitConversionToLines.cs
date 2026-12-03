using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddUnitConversionToLines : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_SalesOrderLines_Shipped",
                table: "SalesOrderLines");

            migrationBuilder.AlterColumn<decimal>(
                name: "Quantity",
                table: "SalesSlipLines",
                type: "decimal(18,5)",
                precision: 18,
                scale: 5,
                nullable: false,
                comment: "数量（赤伝はマイナス）",
                oldClrType: typeof(decimal),
                oldType: "decimal(18,2)",
                oldPrecision: 18,
                oldScale: 2,
                oldComment: "数量（赤伝はマイナス）");

            migrationBuilder.AddColumn<string>(
                name: "BaseUnit",
                table: "SalesSlipLines",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "",
                comment: "基準単位の名称");

            migrationBuilder.AddColumn<decimal>(
                name: "ConversionQuantity",
                table: "SalesSlipLines",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 1m,
                comment: "換算数量（伝票の単位1つが基準単位いくつか）");

            migrationBuilder.AlterColumn<string>(
                name: "Unit",
                table: "SalesOrderLines",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: false,
                comment: "受注した単位（数量と単価はこの単位）",
                oldClrType: typeof(string),
                oldType: "nvarchar(10)",
                oldMaxLength: 10);

            migrationBuilder.AlterColumn<decimal>(
                name: "ShippedQuantity",
                table: "SalesOrderLines",
                type: "decimal(18,5)",
                precision: 18,
                scale: 5,
                nullable: false,
                comment: "出荷済みの数量（基準単位）",
                oldClrType: typeof(decimal),
                oldType: "decimal(18,2)",
                oldPrecision: 18,
                oldScale: 2);

            migrationBuilder.AlterColumn<decimal>(
                name: "LostQuantity",
                table: "SalesOrderLines",
                type: "decimal(18,5)",
                precision: 18,
                scale: 5,
                nullable: false,
                comment: "失注にした数量（基準単位）",
                oldClrType: typeof(decimal),
                oldType: "decimal(18,2)",
                oldPrecision: 18,
                oldScale: 2,
                oldComment: "失注にした数量");

            migrationBuilder.AddColumn<string>(
                name: "BaseUnit",
                table: "SalesOrderLines",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "",
                comment: "基準単位の名称");

            migrationBuilder.AddColumn<decimal>(
                name: "ConversionQuantity",
                table: "SalesOrderLines",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 1m,
                comment: "換算数量（受注した単位1つが基準単位いくつか）");

            // 既存の明細は換算数量1なので、基準単位は伝票の単位と同じ。
            migrationBuilder.Sql("UPDATE SalesOrderLines SET BaseUnit = Unit");
            migrationBuilder.Sql("UPDATE SalesSlipLines SET BaseUnit = Unit");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SalesOrderLines_Conversion",
                table: "SalesOrderLines",
                sql: "[ConversionQuantity] > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SalesOrderLines_Shipped",
                table: "SalesOrderLines",
                sql: "[ShippedQuantity] BETWEEN 0 AND [Quantity] * [ConversionQuantity]");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_SalesOrderLines_Conversion",
                table: "SalesOrderLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SalesOrderLines_Shipped",
                table: "SalesOrderLines");

            migrationBuilder.DropColumn(
                name: "BaseUnit",
                table: "SalesSlipLines");

            migrationBuilder.DropColumn(
                name: "ConversionQuantity",
                table: "SalesSlipLines");

            migrationBuilder.DropColumn(
                name: "BaseUnit",
                table: "SalesOrderLines");

            migrationBuilder.DropColumn(
                name: "ConversionQuantity",
                table: "SalesOrderLines");

            migrationBuilder.AlterColumn<decimal>(
                name: "Quantity",
                table: "SalesSlipLines",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                comment: "数量（赤伝はマイナス）",
                oldClrType: typeof(decimal),
                oldType: "decimal(18,5)",
                oldPrecision: 18,
                oldScale: 5,
                oldComment: "数量（赤伝はマイナス）");

            migrationBuilder.AlterColumn<string>(
                name: "Unit",
                table: "SalesOrderLines",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(10)",
                oldMaxLength: 10,
                oldComment: "受注した単位（数量と単価はこの単位）");

            migrationBuilder.AlterColumn<decimal>(
                name: "ShippedQuantity",
                table: "SalesOrderLines",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,5)",
                oldPrecision: 18,
                oldScale: 5,
                oldComment: "出荷済みの数量（基準単位）");

            migrationBuilder.AlterColumn<decimal>(
                name: "LostQuantity",
                table: "SalesOrderLines",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                comment: "失注にした数量",
                oldClrType: typeof(decimal),
                oldType: "decimal(18,5)",
                oldPrecision: 18,
                oldScale: 5,
                oldComment: "失注にした数量（基準単位）");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SalesOrderLines_Shipped",
                table: "SalesOrderLines",
                sql: "[ShippedQuantity] BETWEEN 0 AND [Quantity]");
        }
    }
}
