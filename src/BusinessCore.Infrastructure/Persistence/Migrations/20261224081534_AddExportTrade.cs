using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddExportTrade : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsExportTrade",
                table: "SalesSlips",
                type: "bit",
                nullable: false,
                defaultValue: false,
                comment: "輸出免税の取引か（登録時点。出荷は受注の値）");

            migrationBuilder.AlterColumn<int>(
                name: "TaxCategory",
                table: "SalesSlipLines",
                type: "int",
                nullable: false,
                comment: "税区分（1=標準、2=軽減、3=輸出免税、4=不課税、9=非課税）",
                oldClrType: typeof(int),
                oldType: "int",
                oldComment: "税区分（1=標準、2=軽減、9=非課税）");

            migrationBuilder.AddColumn<bool>(
                name: "IsExportTrade",
                table: "SalesOrders",
                type: "bit",
                nullable: false,
                defaultValue: false,
                comment: "輸出免税の取引か（受注時点。出荷の伝票に写す）");

            migrationBuilder.AlterColumn<int>(
                name: "TaxCategory",
                table: "SalesOrderLines",
                type: "int",
                nullable: false,
                comment: "受注時点の税区分（1=標準、2=軽減、3=輸出免税、4=不課税、9=非課税）",
                oldClrType: typeof(int),
                oldType: "int",
                oldComment: "受注時点の税区分");

            migrationBuilder.AlterColumn<int>(
                name: "TaxCategory",
                table: "Products",
                type: "int",
                nullable: false,
                comment: "税区分（1=標準、2=軽減、4=不課税、9=非課税。輸出免税は取引で決まるので設定できない）",
                oldClrType: typeof(int),
                oldType: "int",
                oldComment: "税区分（1=標準、2=軽減、9=非課税）");

            migrationBuilder.AddColumn<bool>(
                name: "IsExportTrade",
                table: "Customers",
                type: "bit",
                nullable: false,
                defaultValue: false,
                comment: "輸出免税の取引か（受注・直接売上の初期値）");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsExportTrade",
                table: "SalesSlips");

            migrationBuilder.DropColumn(
                name: "IsExportTrade",
                table: "SalesOrders");

            migrationBuilder.DropColumn(
                name: "IsExportTrade",
                table: "Customers");

            migrationBuilder.AlterColumn<int>(
                name: "TaxCategory",
                table: "SalesSlipLines",
                type: "int",
                nullable: false,
                comment: "税区分（1=標準、2=軽減、9=非課税）",
                oldClrType: typeof(int),
                oldType: "int",
                oldComment: "税区分（1=標準、2=軽減、3=輸出免税、4=不課税、9=非課税）");

            migrationBuilder.AlterColumn<int>(
                name: "TaxCategory",
                table: "SalesOrderLines",
                type: "int",
                nullable: false,
                comment: "受注時点の税区分",
                oldClrType: typeof(int),
                oldType: "int",
                oldComment: "受注時点の税区分（1=標準、2=軽減、3=輸出免税、4=不課税、9=非課税）");

            migrationBuilder.AlterColumn<int>(
                name: "TaxCategory",
                table: "Products",
                type: "int",
                nullable: false,
                comment: "税区分（1=標準、2=軽減、9=非課税）",
                oldClrType: typeof(int),
                oldType: "int",
                oldComment: "税区分（1=標準、2=軽減、4=不課税、9=非課税。輸出免税は取引で決まるので設定できない）");
        }
    }
}
