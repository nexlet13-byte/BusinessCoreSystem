using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTaxInclusive : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "IncludedTaxAmount",
                table: "SalesSlipTaxes",
                type: "decimal(18,0)",
                precision: 18,
                scale: 0,
                nullable: false,
                defaultValue: 0m,
                comment: "内税の明細に含まれる消費税");

            migrationBuilder.AddColumn<decimal>(
                name: "InclusiveAmount",
                table: "SalesSlipTaxes",
                type: "decimal(18,0)",
                precision: 18,
                scale: 0,
                nullable: false,
                defaultValue: 0m,
                comment: "内税（税込単価）の明細の金額の合計（税込）");

            migrationBuilder.AlterColumn<decimal>(
                name: "UnitPrice",
                table: "SalesSlipLines",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                comment: "単価（単価が税込の行は税込）",
                oldClrType: typeof(decimal),
                oldType: "decimal(18,3)",
                oldPrecision: 18,
                oldScale: 3);

            migrationBuilder.AlterColumn<decimal>(
                name: "Amount",
                table: "SalesSlipLines",
                type: "decimal(18,0)",
                precision: 18,
                scale: 0,
                nullable: false,
                comment: "金額（円。数量×単価。単価が税込の行は税込）",
                oldClrType: typeof(decimal),
                oldType: "decimal(18,0)",
                oldPrecision: 18,
                oldComment: "税抜金額（円）");

            migrationBuilder.AddColumn<bool>(
                name: "IsTaxInclusive",
                table: "SalesSlipLines",
                type: "bit",
                nullable: false,
                defaultValue: false,
                comment: "単価が税込（内税）か");

            migrationBuilder.AddColumn<decimal>(
                name: "NetAmount",
                table: "SalesSlipLines",
                type: "decimal(18,0)",
                precision: 18,
                scale: 0,
                nullable: false,
                defaultValue: 0m,
                comment: "税抜金額（円。単価が税抜の行は金額と同じ）");

            migrationBuilder.AlterColumn<decimal>(
                name: "UnitPrice",
                table: "SalesOrderLines",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                comment: "受注時点の単価（税抜。単価が税込の行は税込）",
                oldClrType: typeof(decimal),
                oldType: "decimal(18,3)",
                oldPrecision: 18,
                oldScale: 3,
                oldComment: "受注時点の単価（税抜）");

            migrationBuilder.AlterColumn<decimal>(
                name: "Amount",
                table: "SalesOrderLines",
                type: "decimal(18,0)",
                precision: 18,
                scale: 0,
                nullable: false,
                comment: "金額（円。数量×単価。単価が税込の行は税込）",
                oldClrType: typeof(decimal),
                oldType: "decimal(18,0)",
                oldPrecision: 18,
                oldComment: "税抜金額（円）");

            migrationBuilder.AddColumn<bool>(
                name: "IsTaxInclusive",
                table: "SalesOrderLines",
                type: "bit",
                nullable: false,
                defaultValue: false,
                comment: "単価が税込（内税）か");

            migrationBuilder.AddColumn<decimal>(
                name: "NetAmount",
                table: "SalesOrderLines",
                type: "decimal(18,0)",
                precision: 18,
                scale: 0,
                nullable: false,
                defaultValue: 0m,
                comment: "税抜金額（円。単価が税抜の行は金額と同じ）");

            migrationBuilder.AddColumn<decimal>(
                name: "IncludedTaxAmount",
                table: "InvoiceTaxes",
                type: "decimal(18,0)",
                precision: 18,
                scale: 0,
                nullable: false,
                defaultValue: 0m,
                comment: "内税の明細に含まれる消費税");

            migrationBuilder.AddColumn<decimal>(
                name: "InclusiveAmount",
                table: "InvoiceTaxes",
                type: "decimal(18,0)",
                precision: 18,
                scale: 0,
                nullable: false,
                defaultValue: 0m,
                comment: "内税（税込単価）の明細の金額の合計（税込）");

            migrationBuilder.AddColumn<decimal>(
                name: "IncludedTaxAdjustment",
                table: "Invoices",
                type: "decimal(18,0)",
                precision: 18,
                scale: 0,
                nullable: false,
                defaultValue: 0m,
                comment: "消費税の調整額のうち、内税の明細に含まれる消費税の差（売上と仮受消費税の間で動かす分）");
            // 既存の行は、すべて税抜単価（外税）。税抜金額は金額と同じ。
            migrationBuilder.Sql("UPDATE SalesSlipLines SET NetAmount = Amount");
            migrationBuilder.Sql("UPDATE SalesOrderLines SET NetAmount = Amount");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IncludedTaxAmount",
                table: "SalesSlipTaxes");

            migrationBuilder.DropColumn(
                name: "InclusiveAmount",
                table: "SalesSlipTaxes");

            migrationBuilder.DropColumn(
                name: "IsTaxInclusive",
                table: "SalesSlipLines");

            migrationBuilder.DropColumn(
                name: "NetAmount",
                table: "SalesSlipLines");

            migrationBuilder.DropColumn(
                name: "IsTaxInclusive",
                table: "SalesOrderLines");

            migrationBuilder.DropColumn(
                name: "NetAmount",
                table: "SalesOrderLines");

            migrationBuilder.DropColumn(
                name: "IncludedTaxAmount",
                table: "InvoiceTaxes");

            migrationBuilder.DropColumn(
                name: "InclusiveAmount",
                table: "InvoiceTaxes");

            migrationBuilder.DropColumn(
                name: "IncludedTaxAdjustment",
                table: "Invoices");

            migrationBuilder.AlterColumn<decimal>(
                name: "UnitPrice",
                table: "SalesSlipLines",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,3)",
                oldPrecision: 18,
                oldScale: 3,
                oldComment: "単価（単価が税込の行は税込）");

            migrationBuilder.AlterColumn<decimal>(
                name: "Amount",
                table: "SalesSlipLines",
                type: "decimal(18,0)",
                precision: 18,
                nullable: false,
                comment: "税抜金額（円）",
                oldClrType: typeof(decimal),
                oldType: "decimal(18,0)",
                oldPrecision: 18,
                oldScale: 0,
                oldComment: "金額（円。数量×単価。単価が税込の行は税込）");

            migrationBuilder.AlterColumn<decimal>(
                name: "UnitPrice",
                table: "SalesOrderLines",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                comment: "受注時点の単価（税抜）",
                oldClrType: typeof(decimal),
                oldType: "decimal(18,3)",
                oldPrecision: 18,
                oldScale: 3,
                oldComment: "受注時点の単価（税抜。単価が税込の行は税込）");

            migrationBuilder.AlterColumn<decimal>(
                name: "Amount",
                table: "SalesOrderLines",
                type: "decimal(18,0)",
                precision: 18,
                nullable: false,
                comment: "税抜金額（円）",
                oldClrType: typeof(decimal),
                oldType: "decimal(18,0)",
                oldPrecision: 18,
                oldScale: 0,
                oldComment: "金額（円。数量×単価。単価が税込の行は税込）");
        }
    }
}
