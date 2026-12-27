using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddInventoryCore : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence(
                name: "InventoryOpeningNumbers");

            migrationBuilder.AlterColumn<int>(
                name: "SourceType",
                table: "JournalEntries",
                type: "int",
                nullable: false,
                comment: "仕訳の種別（1=売上、2=入金、3=締めの調整、4=開始残高、5=引当金の開始残高、6=引当金の繰入・戻入、7=開始在庫）",
                oldClrType: typeof(int),
                oldType: "int",
                oldComment: "仕訳の種別（1=売上、2=入金、3=締めの調整、4=開始残高、5=引当金の開始残高、6=引当金の繰入・戻入）");

            migrationBuilder.CreateTable(
                name: "InventoryBalances",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ProductId = table.Column<int>(type: "int", nullable: false, comment: "商品"),
                    WarehouseId = table.Column<int>(type: "int", nullable: false, comment: "倉庫"),
                    LotId = table.Column<int>(type: "int", nullable: false, comment: "ロット（ロットなしは 0）"),
                    Quantity = table.Column<decimal>(type: "decimal(18,5)", precision: 18, scale: 5, nullable: false, comment: "数量（基準単位）"),
                    Amount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "評価額（円）")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InventoryBalances", x => x.Id);
                    table.CheckConstraint("CK_InventoryBalances_EmptyHasNoValue", "[Quantity] > 0 OR [Amount] = 0");
                    table.CheckConstraint("CK_InventoryBalances_NonNegative", "[Quantity] >= 0 AND [Amount] >= 0");
                    table.ForeignKey(
                        name: "FK_InventoryBalances_Products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InventoryBalances_Warehouses_WarehouseId",
                        column: x => x.WarehouseId,
                        principalTable: "Warehouses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                },
                comment: "在庫の現在値（商品 × 倉庫 × ロット）。受払の加算で保つ集計で、更新は台帳（InventoryLedger）の SQL だけが行う。ロットなしは LotId = 0");

            migrationBuilder.CreateTable(
                name: "InventoryMovements",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    MovementDate = table.Column<DateOnly>(type: "date", nullable: false, comment: "受払の日付"),
                    ProductId = table.Column<int>(type: "int", nullable: false, comment: "商品"),
                    WarehouseId = table.Column<int>(type: "int", nullable: false, comment: "倉庫"),
                    LotId = table.Column<int>(type: "int", nullable: false, comment: "ロット（ロットなしは 0）"),
                    Kind = table.Column<int>(type: "int", nullable: false, comment: "種類（1=開始在庫、2=開始在庫の取消）"),
                    Quantity = table.Column<decimal>(type: "decimal(18,5)", precision: 18, scale: 5, nullable: false, comment: "数量（基準単位。入庫はプラス、払出はマイナス）"),
                    Amount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "評価額（円。入庫はプラス、払出はマイナス）"),
                    DocumentNumber = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false, comment: "元になった伝票の番号"),
                    LineNo = table.Column<int>(type: "int", nullable: false, comment: "元になった伝票の行番号"),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InventoryMovements", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InventoryMovements_Products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InventoryMovements_Warehouses_WarehouseId",
                        column: x => x.WarehouseId,
                        principalTable: "Warehouses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                },
                comment: "在庫の受払（在庫の変動の記録。Id は登録の順。在庫は、これの合計と一致する）");

            migrationBuilder.CreateTable(
                name: "InventoryOpenings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OpeningNumber = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false, comment: "開始在庫番号"),
                    WarehouseId = table.Column<int>(type: "int", nullable: false, comment: "倉庫"),
                    OpeningDate = table.Column<DateOnly>(type: "date", nullable: false, comment: "基準日（在庫を引き継ぐ日。仕訳の日付）"),
                    Note = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true, comment: "備考"),
                    TotalAmount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "評価額の合計"),
                    Status = table.Column<int>(type: "int", nullable: false, comment: "状態（1=有効、2=取消）"),
                    JournalEntryId = table.Column<int>(type: "int", nullable: true, comment: "登録の仕訳"),
                    CancelJournalEntryId = table.Column<int>(type: "int", nullable: true, comment: "取消の仕訳"),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InventoryOpenings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InventoryOpenings_JournalEntries_CancelJournalEntryId",
                        column: x => x.CancelJournalEntryId,
                        principalTable: "JournalEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InventoryOpenings_JournalEntries_JournalEntryId",
                        column: x => x.JournalEntryId,
                        principalTable: "JournalEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InventoryOpenings_Warehouses_WarehouseId",
                        column: x => x.WarehouseId,
                        principalTable: "Warehouses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                },
                comment: "開始在庫（前のシステムから引き継ぐ在庫。倉庫と基準日を決めて、複数の商品をまとめて登録する）");

            migrationBuilder.CreateTable(
                name: "InventoryOpeningLines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    InventoryOpeningId = table.Column<int>(type: "int", nullable: false),
                    LineNo = table.Column<int>(type: "int", nullable: false, comment: "行番号"),
                    ProductId = table.Column<int>(type: "int", nullable: false, comment: "商品"),
                    Quantity = table.Column<decimal>(type: "decimal(18,5)", precision: 18, scale: 5, nullable: false, comment: "数量（基準単位）"),
                    Amount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "評価額（円）")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InventoryOpeningLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InventoryOpeningLines_InventoryOpenings_InventoryOpeningId",
                        column: x => x.InventoryOpeningId,
                        principalTable: "InventoryOpenings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_InventoryOpeningLines_Products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                },
                comment: "開始在庫の明細");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryBalances_ProductId_WarehouseId_LotId",
                table: "InventoryBalances",
                columns: new[] { "ProductId", "WarehouseId", "LotId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_InventoryBalances_WarehouseId",
                table: "InventoryBalances",
                column: "WarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryMovements_DocumentNumber",
                table: "InventoryMovements",
                column: "DocumentNumber");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryMovements_ProductId_WarehouseId_MovementDate",
                table: "InventoryMovements",
                columns: new[] { "ProductId", "WarehouseId", "MovementDate" });

            migrationBuilder.CreateIndex(
                name: "IX_InventoryMovements_WarehouseId",
                table: "InventoryMovements",
                column: "WarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryOpeningLines_InventoryOpeningId_LineNo",
                table: "InventoryOpeningLines",
                columns: new[] { "InventoryOpeningId", "LineNo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_InventoryOpeningLines_ProductId",
                table: "InventoryOpeningLines",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryOpenings_CancelJournalEntryId",
                table: "InventoryOpenings",
                column: "CancelJournalEntryId",
                unique: true,
                filter: "[CancelJournalEntryId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryOpenings_JournalEntryId",
                table: "InventoryOpenings",
                column: "JournalEntryId",
                unique: true,
                filter: "[JournalEntryId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryOpenings_OpeningNumber",
                table: "InventoryOpenings",
                column: "OpeningNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_InventoryOpenings_WarehouseId_OpeningDate",
                table: "InventoryOpenings",
                columns: new[] { "WarehouseId", "OpeningDate" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "InventoryBalances");

            migrationBuilder.DropTable(
                name: "InventoryMovements");

            migrationBuilder.DropTable(
                name: "InventoryOpeningLines");

            migrationBuilder.DropTable(
                name: "InventoryOpenings");

            migrationBuilder.DropSequence(
                name: "InventoryOpeningNumbers");

            migrationBuilder.AlterColumn<int>(
                name: "SourceType",
                table: "JournalEntries",
                type: "int",
                nullable: false,
                comment: "仕訳の種別（1=売上、2=入金、3=締めの調整、4=開始残高、5=引当金の開始残高、6=引当金の繰入・戻入）",
                oldClrType: typeof(int),
                oldType: "int",
                oldComment: "仕訳の種別（1=売上、2=入金、3=締めの調整、4=開始残高、5=引当金の開始残高、6=引当金の繰入・戻入、7=開始在庫）");
        }
    }
}
