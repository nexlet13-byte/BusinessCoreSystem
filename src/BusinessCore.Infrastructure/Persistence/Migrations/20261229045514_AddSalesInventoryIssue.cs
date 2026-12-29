using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSalesInventoryIssue : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CostJournalEntryId",
                table: "SalesSlips",
                type: "int",
                nullable: true,
                comment: "売上原価の仕訳（売上の仕訳とは別。原価が0の伝票は null）");

            migrationBuilder.AddColumn<int>(
                name: "WarehouseId",
                table: "SalesSlips",
                type: "int",
                nullable: true,
                comment: "出荷元の倉庫（在庫管理品を出荷した伝票だけ。赤伝・訂正後の伝票は元と同じ）");

            migrationBuilder.AddColumn<decimal>(
                name: "CostAmount",
                table: "SalesSlipLines",
                type: "decimal(18,0)",
                precision: 18,
                scale: 0,
                nullable: true,
                comment: "原価（円。在庫管理品の行は、出荷で払い出した在庫の評価額。赤伝はマイナス。原価のない行は null）");

            migrationBuilder.AddColumn<int>(
                name: "CostKind",
                table: "SalesSlipLines",
                type: "int",
                nullable: true,
                comment: "原価の種類（1=在庫の払出原価、null=原価なし）");

            migrationBuilder.AlterColumn<int>(
                name: "SourceType",
                table: "JournalEntries",
                type: "int",
                nullable: false,
                comment: "仕訳の種別（1=売上、2=入金、3=締めの調整、4=開始残高、5=引当金の開始残高、6=引当金の繰入・戻入、7=開始在庫、8=入荷、9=売上原価）",
                oldClrType: typeof(int),
                oldType: "int",
                oldComment: "仕訳の種別（1=売上、2=入金、3=締めの調整、4=開始残高、5=引当金の開始残高、6=引当金の繰入・戻入、7=開始在庫）");

            migrationBuilder.AlterColumn<int>(
                name: "Kind",
                table: "InventoryMovements",
                type: "int",
                nullable: false,
                comment: "種類（1=開始在庫、2=開始在庫の取消、3=入荷、4=入荷の取消、5=出荷、6=出荷の戻し）",
                oldClrType: typeof(int),
                oldType: "int",
                oldComment: "種類（1=開始在庫、2=開始在庫の取消）");

            migrationBuilder.CreateIndex(
                name: "IX_SalesSlips_CostJournalEntryId",
                table: "SalesSlips",
                column: "CostJournalEntryId",
                unique: true,
                filter: "[CostJournalEntryId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_SalesSlips_WarehouseId",
                table: "SalesSlips",
                column: "WarehouseId");

            migrationBuilder.AddForeignKey(
                name: "FK_SalesSlips_JournalEntries_CostJournalEntryId",
                table: "SalesSlips",
                column: "CostJournalEntryId",
                principalTable: "JournalEntries",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SalesSlips_Warehouses_WarehouseId",
                table: "SalesSlips",
                column: "WarehouseId",
                principalTable: "Warehouses",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_SalesSlips_JournalEntries_CostJournalEntryId",
                table: "SalesSlips");

            migrationBuilder.DropForeignKey(
                name: "FK_SalesSlips_Warehouses_WarehouseId",
                table: "SalesSlips");

            migrationBuilder.DropIndex(
                name: "IX_SalesSlips_CostJournalEntryId",
                table: "SalesSlips");

            migrationBuilder.DropIndex(
                name: "IX_SalesSlips_WarehouseId",
                table: "SalesSlips");

            migrationBuilder.DropColumn(
                name: "CostJournalEntryId",
                table: "SalesSlips");

            migrationBuilder.DropColumn(
                name: "WarehouseId",
                table: "SalesSlips");

            migrationBuilder.DropColumn(
                name: "CostAmount",
                table: "SalesSlipLines");

            migrationBuilder.DropColumn(
                name: "CostKind",
                table: "SalesSlipLines");

            migrationBuilder.AlterColumn<int>(
                name: "SourceType",
                table: "JournalEntries",
                type: "int",
                nullable: false,
                comment: "仕訳の種別（1=売上、2=入金、3=締めの調整、4=開始残高、5=引当金の開始残高、6=引当金の繰入・戻入、7=開始在庫）",
                oldClrType: typeof(int),
                oldType: "int",
                oldComment: "仕訳の種別（1=売上、2=入金、3=締めの調整、4=開始残高、5=引当金の開始残高、6=引当金の繰入・戻入、7=開始在庫、8=入荷、9=売上原価）");

            migrationBuilder.AlterColumn<int>(
                name: "Kind",
                table: "InventoryMovements",
                type: "int",
                nullable: false,
                comment: "種類（1=開始在庫、2=開始在庫の取消）",
                oldClrType: typeof(int),
                oldType: "int",
                oldComment: "種類（1=開始在庫、2=開始在庫の取消、3=入荷、4=入荷の取消、5=出荷、6=出荷の戻し）");
        }
    }
}
