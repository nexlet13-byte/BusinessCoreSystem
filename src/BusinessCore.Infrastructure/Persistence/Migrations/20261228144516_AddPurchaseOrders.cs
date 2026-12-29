using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPurchaseOrders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence(
                name: "PurchaseOrderNumbers");

            migrationBuilder.AlterColumn<int>(
                name: "Kind",
                table: "SubmissionRecords",
                type: "int",
                nullable: false,
                comment: "種類（1=受注、2=出荷・売上、3=入金、4=開始在庫、5=発注）",
                oldClrType: typeof(int),
                oldType: "int",
                oldComment: "種類（1=受注、2=出荷・売上、3=入金）");

            migrationBuilder.CreateTable(
                name: "PurchaseOrders",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrderNumber = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false, comment: "発注番号"),
                    SupplierId = table.Column<int>(type: "int", nullable: false, comment: "仕入先"),
                    WarehouseId = table.Column<int>(type: "int", nullable: false, comment: "入荷先の倉庫"),
                    OrderDate = table.Column<DateOnly>(type: "date", nullable: false, comment: "発注日"),
                    ExpectedDate = table.Column<DateOnly>(type: "date", nullable: true, comment: "納期（入荷の予定日）"),
                    Note = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true, comment: "備考"),
                    TaxRounding = table.Column<int>(type: "int", nullable: false, comment: "発注時点の消費税の端数処理（1=切捨、2=四捨五入、3=切上）"),
                    AmountRounding = table.Column<int>(type: "int", nullable: false, comment: "発注時点の金額の端数処理（1=切捨、2=四捨五入、3=切上）"),
                    Status = table.Column<int>(type: "int", nullable: false, comment: "状態（1=発注済、9=取消）"),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PurchaseOrders", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PurchaseOrders_Suppliers_SupplierId",
                        column: x => x.SupplierId,
                        principalTable: "Suppliers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PurchaseOrders_Warehouses_WarehouseId",
                        column: x => x.WarehouseId,
                        principalTable: "Warehouses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                },
                comment: "発注（仕入先への注文。入荷するまで、仕訳も在庫も動かない）");

            migrationBuilder.CreateTable(
                name: "PurchaseOrderLines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PurchaseOrderId = table.Column<int>(type: "int", nullable: false),
                    LineNo = table.Column<int>(type: "int", nullable: false),
                    ProductId = table.Column<int>(type: "int", nullable: false, comment: "商品"),
                    ProductName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, comment: "発注時点の商品名"),
                    Unit = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false, comment: "発注した単位（数量と単価はこの単位）"),
                    BaseUnit = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false, comment: "基準単位の名称"),
                    ConversionQuantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false, defaultValue: 1m, comment: "換算数量（発注した単位1つが基準単位いくつか）"),
                    Quantity = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false, comment: "数量（発注した単位）"),
                    UnitPrice = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false, comment: "単価（税抜。発注した単位あたり）"),
                    TaxCategory = table.Column<int>(type: "int", nullable: false, comment: "発注時点の税区分（1=標準、2=軽減、4=不課税、9=非課税）"),
                    Amount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "金額（円。税抜。数量×単価）")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PurchaseOrderLines", x => x.Id);
                    table.CheckConstraint("CK_PurchaseOrderLines_Conversion", "[ConversionQuantity] > 0");
                    table.CheckConstraint("CK_PurchaseOrderLines_Quantity", "[Quantity] > 0");
                    table.ForeignKey(
                        name: "FK_PurchaseOrderLines_Products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PurchaseOrderLines_PurchaseOrders_PurchaseOrderId",
                        column: x => x.PurchaseOrderId,
                        principalTable: "PurchaseOrders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                },
                comment: "発注明細");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseOrderLines_ProductId",
                table: "PurchaseOrderLines",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseOrderLines_PurchaseOrderId_LineNo",
                table: "PurchaseOrderLines",
                columns: new[] { "PurchaseOrderId", "LineNo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseOrders_OrderDate",
                table: "PurchaseOrders",
                column: "OrderDate");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseOrders_OrderNumber",
                table: "PurchaseOrders",
                column: "OrderNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseOrders_SupplierId_OrderDate",
                table: "PurchaseOrders",
                columns: new[] { "SupplierId", "OrderDate" });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseOrders_WarehouseId",
                table: "PurchaseOrders",
                column: "WarehouseId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PurchaseOrderLines");

            migrationBuilder.DropTable(
                name: "PurchaseOrders");

            migrationBuilder.DropSequence(
                name: "PurchaseOrderNumbers");

            migrationBuilder.AlterColumn<int>(
                name: "Kind",
                table: "SubmissionRecords",
                type: "int",
                nullable: false,
                comment: "種類（1=受注、2=出荷・売上、3=入金）",
                oldClrType: typeof(int),
                oldType: "int",
                oldComment: "種類（1=受注、2=出荷・売上、3=入金、4=開始在庫、5=発注）");
        }
    }
}
