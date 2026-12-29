using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOrderWarehouseAndReturnCost : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<decimal>(
                name: "CostAmount",
                table: "SalesSlipLines",
                type: "decimal(18,0)",
                precision: 18,
                scale: 0,
                nullable: true,
                comment: "原価（円。在庫管理品の行は、払い出した在庫の評価額。在庫に戻した返品の行は戻した評価額のマイナス。赤伝は符号が逆。原価のない行（廃棄した返品を含む）は null）",
                oldClrType: typeof(decimal),
                oldType: "decimal(18,0)",
                oldPrecision: 18,
                oldNullable: true,
                oldComment: "原価（円。在庫管理品の行は、出荷で払い出した在庫の評価額。赤伝はマイナス。原価のない行は null）");

            migrationBuilder.AddColumn<int>(
                name: "WarehouseId",
                table: "SalesOrders",
                type: "int",
                nullable: true,
                comment: "出荷元の倉庫（任意。出荷の画面の初期値。null は会社マスタの既定の倉庫）");

            migrationBuilder.CreateIndex(
                name: "IX_SalesOrders_WarehouseId",
                table: "SalesOrders",
                column: "WarehouseId");

            migrationBuilder.AddForeignKey(
                name: "FK_SalesOrders_Warehouses_WarehouseId",
                table: "SalesOrders",
                column: "WarehouseId",
                principalTable: "Warehouses",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_SalesOrders_Warehouses_WarehouseId",
                table: "SalesOrders");

            migrationBuilder.DropIndex(
                name: "IX_SalesOrders_WarehouseId",
                table: "SalesOrders");

            migrationBuilder.DropColumn(
                name: "WarehouseId",
                table: "SalesOrders");

            migrationBuilder.AlterColumn<decimal>(
                name: "CostAmount",
                table: "SalesSlipLines",
                type: "decimal(18,0)",
                precision: 18,
                nullable: true,
                comment: "原価（円。在庫管理品の行は、出荷で払い出した在庫の評価額。赤伝はマイナス。原価のない行は null）",
                oldClrType: typeof(decimal),
                oldType: "decimal(18,0)",
                oldPrecision: 18,
                oldScale: 0,
                oldNullable: true,
                oldComment: "原価（円。在庫管理品の行は、払い出した在庫の評価額。在庫に戻した返品の行は戻した評価額のマイナス。赤伝は符号が逆。原価のない行（廃棄した返品を含む）は null）");
        }
    }
}
