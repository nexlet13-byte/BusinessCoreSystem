using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPurchaseReturns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_SupplierInvoiceLines_Kind",
                table: "SupplierInvoiceLines");

            migrationBuilder.CreateSequence(
                name: "PurchaseReturnNumbers");

            migrationBuilder.AlterTable(
                name: "SupplierInvoiceLines",
                comment: "仕入先の請求書の明細（入荷・仕入返品の明細に結びつく行と、勘定科目で入れる行）",
                oldComment: "仕入先の請求書の明細（入荷の明細に結びつく行と、勘定科目で入れる行）");

            migrationBuilder.AlterColumn<decimal>(
                name: "Quantity",
                table: "SupplierInvoiceLines",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                comment: "請求数量（入荷した単位。返品の行はマイナス。結びつかない行は0）",
                oldClrType: typeof(decimal),
                oldType: "decimal(18,2)",
                oldPrecision: 18,
                oldScale: 2,
                oldComment: "請求数量（入荷した単位。結びつかない行は0）");

            migrationBuilder.AlterColumn<decimal>(
                name: "ProvisionalAmount",
                table: "SupplierInvoiceLines",
                type: "decimal(18,0)",
                precision: 18,
                scale: 0,
                nullable: false,
                comment: "入荷・返品の暫定の金額（円。税抜。結びつく行だけ。返品の行はマイナス）",
                oldClrType: typeof(decimal),
                oldType: "decimal(18,0)",
                oldPrecision: 18,
                oldComment: "入荷の暫定の金額（円。税抜。結びつく行だけ）");

            migrationBuilder.AlterColumn<int>(
                name: "ProductId",
                table: "SupplierInvoiceLines",
                type: "int",
                nullable: true,
                comment: "商品（入荷・返品に結びつく行だけ）",
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true,
                oldComment: "商品（入荷に結びつく行だけ）");

            migrationBuilder.AlterColumn<decimal>(
                name: "Amount",
                table: "SupplierInvoiceLines",
                type: "decimal(18,0)",
                precision: 18,
                scale: 0,
                nullable: false,
                comment: "請求書の金額（円。税抜。返品・値引きなどはマイナス）",
                oldClrType: typeof(decimal),
                oldType: "decimal(18,0)",
                oldPrecision: 18,
                oldComment: "請求書の金額（円。税抜。値引きなどはマイナス）");

            migrationBuilder.AlterColumn<int>(
                name: "AccountId",
                table: "SupplierInvoiceLines",
                type: "int",
                nullable: true,
                comment: "勘定科目（入荷・返品に結びつかない行だけ）",
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true,
                oldComment: "勘定科目（入荷に結びつかない行だけ）");

            migrationBuilder.AddColumn<int>(
                name: "PurchaseReturnLineId",
                table: "SupplierInvoiceLines",
                type: "int",
                nullable: true,
                comment: "結びつけた仕入返品の明細（結びつかない行は空）");

            migrationBuilder.CreateTable(
                name: "PurchaseReturns",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ReturnNumber = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false, comment: "返品番号"),
                    SupplierId = table.Column<int>(type: "int", nullable: false, comment: "仕入先"),
                    WarehouseId = table.Column<int>(type: "int", nullable: false, comment: "返品する商品を出す倉庫"),
                    ReturnDate = table.Column<DateOnly>(type: "date", nullable: false, comment: "返品日（在庫と仕訳の日付）"),
                    Note = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true, comment: "備考"),
                    TaxRounding = table.Column<int>(type: "int", nullable: false, comment: "返品時点の消費税の端数処理（1=切捨、2=四捨五入、3=切上）"),
                    AmountRounding = table.Column<int>(type: "int", nullable: false, comment: "返品時点の金額の端数処理（1=切捨、2=四捨五入、3=切上）"),
                    Status = table.Column<int>(type: "int", nullable: false, comment: "状態（1=返品済、9=取消）"),
                    SupplierInvoiceId = table.Column<int>(type: "int", nullable: true, comment: "仕入を確定した請求書（空なら未仕入。請求書の取消で空に戻る）"),
                    JournalEntryId = table.Column<int>(type: "int", nullable: true, comment: "返品の仕訳"),
                    CancelJournalEntryId = table.Column<int>(type: "int", nullable: true, comment: "取消の仕訳"),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PurchaseReturns", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PurchaseReturns_JournalEntries_CancelJournalEntryId",
                        column: x => x.CancelJournalEntryId,
                        principalTable: "JournalEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PurchaseReturns_JournalEntries_JournalEntryId",
                        column: x => x.JournalEntryId,
                        principalTable: "JournalEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PurchaseReturns_SupplierInvoices_SupplierInvoiceId",
                        column: x => x.SupplierInvoiceId,
                        principalTable: "SupplierInvoices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PurchaseReturns_Suppliers_SupplierId",
                        column: x => x.SupplierId,
                        principalTable: "Suppliers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PurchaseReturns_Warehouses_WarehouseId",
                        column: x => x.WarehouseId,
                        principalTable: "Warehouses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                },
                comment: "仕入返品（仕入先へ返して在庫から出す。金額は暫定の単価。仕入先の赤伝で確定するまでは未仕入）");

            migrationBuilder.CreateTable(
                name: "PurchaseReturnLines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PurchaseReturnId = table.Column<int>(type: "int", nullable: false),
                    LineNo = table.Column<int>(type: "int", nullable: false, comment: "行番号"),
                    ProductId = table.Column<int>(type: "int", nullable: false, comment: "商品"),
                    ProductName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, comment: "返品時点の商品名"),
                    Unit = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false, comment: "返品した単位（数量と単価はこの単位）"),
                    BaseUnit = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false, comment: "基準単位の名称"),
                    ConversionQuantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false, defaultValue: 1m, comment: "換算数量（返品した単位1つが基準単位いくつか）"),
                    Quantity = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false, comment: "返品した数量（返品した単位）"),
                    UnitPrice = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false, comment: "暫定の単価（税抜。返品した単位あたり）"),
                    TaxCategory = table.Column<int>(type: "int", nullable: false, comment: "返品時点の税区分（1=標準、2=軽減、4=不課税、9=非課税）"),
                    Amount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "金額（円。税抜。買掛金から減らす額）"),
                    IssuedAmount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "在庫から出した評価額（円。出したときの平均単価で払い出した額）")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PurchaseReturnLines", x => x.Id);
                    table.CheckConstraint("CK_PurchaseReturnLines_Conversion", "[ConversionQuantity] > 0");
                    table.CheckConstraint("CK_PurchaseReturnLines_Quantity", "[Quantity] > 0");
                    table.ForeignKey(
                        name: "FK_PurchaseReturnLines_Products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PurchaseReturnLines_PurchaseReturns_PurchaseReturnId",
                        column: x => x.PurchaseReturnId,
                        principalTable: "PurchaseReturns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                },
                comment: "仕入返品明細");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierInvoiceLines_PurchaseReturnLineId",
                table: "SupplierInvoiceLines",
                column: "PurchaseReturnLineId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SupplierInvoiceLines_Kind",
                table: "SupplierInvoiceLines",
                sql: "([ReceivingLineId] IS NOT NULL AND [PurchaseReturnLineId] IS NULL AND [AccountId] IS NULL) OR ([ReceivingLineId] IS NULL AND [PurchaseReturnLineId] IS NOT NULL AND [AccountId] IS NULL) OR ([ReceivingLineId] IS NULL AND [PurchaseReturnLineId] IS NULL AND [AccountId] IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseReturnLines_ProductId",
                table: "PurchaseReturnLines",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseReturnLines_PurchaseReturnId_LineNo",
                table: "PurchaseReturnLines",
                columns: new[] { "PurchaseReturnId", "LineNo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseReturns_CancelJournalEntryId",
                table: "PurchaseReturns",
                column: "CancelJournalEntryId",
                unique: true,
                filter: "[CancelJournalEntryId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseReturns_JournalEntryId",
                table: "PurchaseReturns",
                column: "JournalEntryId",
                unique: true,
                filter: "[JournalEntryId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseReturns_ReturnDate",
                table: "PurchaseReturns",
                column: "ReturnDate");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseReturns_ReturnNumber",
                table: "PurchaseReturns",
                column: "ReturnNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseReturns_SupplierId_ReturnDate",
                table: "PurchaseReturns",
                columns: new[] { "SupplierId", "ReturnDate" });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseReturns_SupplierInvoiceId",
                table: "PurchaseReturns",
                column: "SupplierInvoiceId");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseReturns_WarehouseId",
                table: "PurchaseReturns",
                column: "WarehouseId");

            migrationBuilder.AddForeignKey(
                name: "FK_SupplierInvoiceLines_PurchaseReturnLines_PurchaseReturnLineId",
                table: "SupplierInvoiceLines",
                column: "PurchaseReturnLineId",
                principalTable: "PurchaseReturnLines",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_SupplierInvoiceLines_PurchaseReturnLines_PurchaseReturnLineId",
                table: "SupplierInvoiceLines");

            migrationBuilder.DropTable(
                name: "PurchaseReturnLines");

            migrationBuilder.DropTable(
                name: "PurchaseReturns");

            migrationBuilder.DropIndex(
                name: "IX_SupplierInvoiceLines_PurchaseReturnLineId",
                table: "SupplierInvoiceLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SupplierInvoiceLines_Kind",
                table: "SupplierInvoiceLines");

            migrationBuilder.DropColumn(
                name: "PurchaseReturnLineId",
                table: "SupplierInvoiceLines");

            migrationBuilder.DropSequence(
                name: "PurchaseReturnNumbers");

            migrationBuilder.AlterTable(
                name: "SupplierInvoiceLines",
                comment: "仕入先の請求書の明細（入荷の明細に結びつく行と、勘定科目で入れる行）",
                oldComment: "仕入先の請求書の明細（入荷・仕入返品の明細に結びつく行と、勘定科目で入れる行）");

            migrationBuilder.AlterColumn<decimal>(
                name: "Quantity",
                table: "SupplierInvoiceLines",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                comment: "請求数量（入荷した単位。結びつかない行は0）",
                oldClrType: typeof(decimal),
                oldType: "decimal(18,2)",
                oldPrecision: 18,
                oldScale: 2,
                oldComment: "請求数量（入荷した単位。返品の行はマイナス。結びつかない行は0）");

            migrationBuilder.AlterColumn<decimal>(
                name: "ProvisionalAmount",
                table: "SupplierInvoiceLines",
                type: "decimal(18,0)",
                precision: 18,
                nullable: false,
                comment: "入荷の暫定の金額（円。税抜。結びつく行だけ）",
                oldClrType: typeof(decimal),
                oldType: "decimal(18,0)",
                oldPrecision: 18,
                oldScale: 0,
                oldComment: "入荷・返品の暫定の金額（円。税抜。結びつく行だけ。返品の行はマイナス）");

            migrationBuilder.AlterColumn<int>(
                name: "ProductId",
                table: "SupplierInvoiceLines",
                type: "int",
                nullable: true,
                comment: "商品（入荷に結びつく行だけ）",
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true,
                oldComment: "商品（入荷・返品に結びつく行だけ）");

            migrationBuilder.AlterColumn<decimal>(
                name: "Amount",
                table: "SupplierInvoiceLines",
                type: "decimal(18,0)",
                precision: 18,
                nullable: false,
                comment: "請求書の金額（円。税抜。値引きなどはマイナス）",
                oldClrType: typeof(decimal),
                oldType: "decimal(18,0)",
                oldPrecision: 18,
                oldScale: 0,
                oldComment: "請求書の金額（円。税抜。返品・値引きなどはマイナス）");

            migrationBuilder.AlterColumn<int>(
                name: "AccountId",
                table: "SupplierInvoiceLines",
                type: "int",
                nullable: true,
                comment: "勘定科目（入荷に結びつかない行だけ）",
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true,
                oldComment: "勘定科目（入荷・返品に結びつかない行だけ）");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SupplierInvoiceLines_Kind",
                table: "SupplierInvoiceLines",
                sql: "([ReceivingLineId] IS NOT NULL AND [AccountId] IS NULL) OR ([ReceivingLineId] IS NULL AND [AccountId] IS NOT NULL)");
        }
    }
}
