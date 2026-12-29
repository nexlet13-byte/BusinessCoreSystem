using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddReceivings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence(
                name: "ReceivingNumbers");

            migrationBuilder.AlterColumn<int>(
                name: "Status",
                table: "PurchaseOrders",
                type: "int",
                nullable: false,
                comment: "状態（1=発注済、2=一部入荷、3=入荷完了、4=打ち切り、9=取消）",
                oldClrType: typeof(int),
                oldType: "int",
                oldComment: "状態（1=発注済、9=取消）");

            migrationBuilder.AddColumn<decimal>(
                name: "ReceivedQuantity",
                table: "PurchaseOrderLines",
                type: "decimal(18,5)",
                precision: 18,
                scale: 5,
                nullable: false,
                defaultValue: 0m,
                comment: "入荷した数量（基準単位。合格した数量。入荷の取消で減る）");

            migrationBuilder.CreateTable(
                name: "Receivings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ReceivingNumber = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false, comment: "入荷番号"),
                    SupplierId = table.Column<int>(type: "int", nullable: false, comment: "仕入先"),
                    WarehouseId = table.Column<int>(type: "int", nullable: false, comment: "入荷先の倉庫"),
                    ReceivingDate = table.Column<DateOnly>(type: "date", nullable: false, comment: "入荷日（在庫と仕訳の日付）"),
                    Note = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true, comment: "備考"),
                    TaxRounding = table.Column<int>(type: "int", nullable: false, comment: "入荷時点の消費税の端数処理（1=切捨、2=四捨五入、3=切上）"),
                    AmountRounding = table.Column<int>(type: "int", nullable: false, comment: "入荷時点の金額の端数処理（1=切捨、2=四捨五入、3=切上）"),
                    Status = table.Column<int>(type: "int", nullable: false, comment: "状態（1=入荷済、9=取消）"),
                    JournalEntryId = table.Column<int>(type: "int", nullable: true, comment: "入荷の仕訳"),
                    CancelJournalEntryId = table.Column<int>(type: "int", nullable: true, comment: "取消の仕訳"),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Receivings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Receivings_JournalEntries_CancelJournalEntryId",
                        column: x => x.CancelJournalEntryId,
                        principalTable: "JournalEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Receivings_JournalEntries_JournalEntryId",
                        column: x => x.JournalEntryId,
                        principalTable: "JournalEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Receivings_Suppliers_SupplierId",
                        column: x => x.SupplierId,
                        principalTable: "Suppliers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Receivings_Warehouses_WarehouseId",
                        column: x => x.WarehouseId,
                        principalTable: "Warehouses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                },
                comment: "入荷（検品して在庫に入れる。金額は暫定の単価。仕入先の請求書で確定するまでは未仕入）");

            migrationBuilder.CreateTable(
                name: "ReceivingLines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ReceivingId = table.Column<int>(type: "int", nullable: false),
                    LineNo = table.Column<int>(type: "int", nullable: false, comment: "行番号"),
                    PurchaseOrderLineId = table.Column<int>(type: "int", nullable: true, comment: "元の発注明細（発注のない入荷は空）"),
                    ProductId = table.Column<int>(type: "int", nullable: false, comment: "商品"),
                    ProductName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, comment: "入荷時点の商品名"),
                    Unit = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false, comment: "入荷した単位（数量と単価はこの単位）"),
                    BaseUnit = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false, comment: "基準単位の名称"),
                    ConversionQuantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false, defaultValue: 1m, comment: "換算数量（入荷した単位1つが基準単位いくつか）"),
                    Quantity = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false, comment: "納品された数量（入荷した単位）"),
                    RejectedQuantity = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false, comment: "検品で不合格にした数量（入荷した単位。在庫に入らず、発注残に戻る）"),
                    UnitPrice = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false, comment: "暫定の単価（税抜。入荷した単位あたり）"),
                    TaxCategory = table.Column<int>(type: "int", nullable: false, comment: "入荷時点の税区分（1=標準、2=軽減、4=不課税、9=非課税）"),
                    Amount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "金額（円。税抜。合格した数量×単価。在庫に入る評価額と同じ）")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReceivingLines", x => x.Id);
                    table.CheckConstraint("CK_ReceivingLines_Conversion", "[ConversionQuantity] > 0");
                    table.CheckConstraint("CK_ReceivingLines_Quantity", "[Quantity] > 0 AND [RejectedQuantity] >= 0 AND [RejectedQuantity] <= [Quantity]");
                    table.ForeignKey(
                        name: "FK_ReceivingLines_Products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ReceivingLines_PurchaseOrderLines_PurchaseOrderLineId",
                        column: x => x.PurchaseOrderLineId,
                        principalTable: "PurchaseOrderLines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ReceivingLines_Receivings_ReceivingId",
                        column: x => x.ReceivingId,
                        principalTable: "Receivings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                },
                comment: "入荷明細");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PurchaseOrderLines_Received",
                table: "PurchaseOrderLines",
                sql: "[ReceivedQuantity] >= 0");

            migrationBuilder.CreateIndex(
                name: "IX_ReceivingLines_ProductId",
                table: "ReceivingLines",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_ReceivingLines_PurchaseOrderLineId",
                table: "ReceivingLines",
                column: "PurchaseOrderLineId");

            migrationBuilder.CreateIndex(
                name: "IX_ReceivingLines_ReceivingId_LineNo",
                table: "ReceivingLines",
                columns: new[] { "ReceivingId", "LineNo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Receivings_CancelJournalEntryId",
                table: "Receivings",
                column: "CancelJournalEntryId",
                unique: true,
                filter: "[CancelJournalEntryId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Receivings_JournalEntryId",
                table: "Receivings",
                column: "JournalEntryId",
                unique: true,
                filter: "[JournalEntryId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Receivings_ReceivingDate",
                table: "Receivings",
                column: "ReceivingDate");

            migrationBuilder.CreateIndex(
                name: "IX_Receivings_ReceivingNumber",
                table: "Receivings",
                column: "ReceivingNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Receivings_SupplierId_ReceivingDate",
                table: "Receivings",
                columns: new[] { "SupplierId", "ReceivingDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Receivings_WarehouseId",
                table: "Receivings",
                column: "WarehouseId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ReceivingLines");

            migrationBuilder.DropTable(
                name: "Receivings");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PurchaseOrderLines_Received",
                table: "PurchaseOrderLines");

            migrationBuilder.DropColumn(
                name: "ReceivedQuantity",
                table: "PurchaseOrderLines");

            migrationBuilder.DropSequence(
                name: "ReceivingNumbers");

            migrationBuilder.AlterColumn<int>(
                name: "Status",
                table: "PurchaseOrders",
                type: "int",
                nullable: false,
                comment: "状態（1=発注済、9=取消）",
                oldClrType: typeof(int),
                oldType: "int",
                oldComment: "状態（1=発注済、2=一部入荷、3=入荷完了、4=打ち切り、9=取消）");
        }
    }
}
