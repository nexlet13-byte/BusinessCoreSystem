using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPurchasingMasters : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "PurchasePrice",
                table: "ProductUnits",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: true,
                comment: "この単位の仕入単価（税抜。空は原価単価×換算数量）");

            migrationBuilder.AddColumn<decimal>(
                name: "CostPrice",
                table: "Products",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m,
                comment: "原価単価（基準単位あたり・税抜）");

            migrationBuilder.AddColumn<int>(
                name: "CostUpdateMethod",
                table: "Products",
                type: "int",
                nullable: false,
                defaultValue: 1,
                comment: "原価単価の更新方法（1=固定、2=最終仕入、3=移動平均、4=先入先出）");

            migrationBuilder.AddColumn<int>(
                name: "InventoryControl",
                table: "Products",
                type: "int",
                nullable: false,
                defaultValue: 1,
                comment: "在庫区分（1=管理しない、2=商品×倉庫、3=ロット）");

            migrationBuilder.AddColumn<int>(
                name: "InventoryValuation",
                table: "Products",
                type: "int",
                nullable: false,
                defaultValue: 1,
                comment: "在庫の評価方法（1=移動平均法、2=先入先出法）");

            migrationBuilder.AddColumn<int>(
                name: "DefaultWarehouseId",
                table: "CompanyProfiles",
                type: "int",
                nullable: true,
                comment: "既定の倉庫（入荷などの倉庫の初期値。null=未設定）");

            migrationBuilder.CreateTable(
                name: "Suppliers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false, comment: "仕入先コード"),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, comment: "仕入先名"),
                    NameKana = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    InvoiceRegistrationNumber = table.Column<string>(type: "nvarchar(14)", maxLength: 14, nullable: true, comment: "適格請求書発行事業者の登録番号（T＋13桁。空は登録なし）"),
                    ClosingDayValue = table.Column<int>(type: "int", nullable: false, comment: "締日（1-28、99=末日）"),
                    PaymentMonthOffset = table.Column<int>(type: "int", nullable: false, comment: "支払月（0=当月、1=翌月…）"),
                    PaymentDayValue = table.Column<int>(type: "int", nullable: false, comment: "支払日（1-28、99=末日）"),
                    TaxRounding = table.Column<int>(type: "int", nullable: true, comment: "消費税の端数処理（null=会社の設定）"),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Suppliers", x => x.Id);
                    table.CheckConstraint("CK_Suppliers_ClosingDay", "[ClosingDayValue] BETWEEN 1 AND 28 OR [ClosingDayValue] = 99");
                    table.CheckConstraint("CK_Suppliers_PaymentDay", "[PaymentDayValue] BETWEEN 1 AND 28 OR [PaymentDayValue] = 99");
                },
                comment: "仕入先マスタ");

            migrationBuilder.CreateTable(
                name: "Warehouses",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false, comment: "倉庫コード"),
                    Name = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false, comment: "倉庫名"),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Warehouses", x => x.Id);
                },
                comment: "倉庫マスタ");

            migrationBuilder.CreateIndex(
                name: "IX_JournalLines_SupplierId",
                table: "JournalLines",
                column: "SupplierId");

            migrationBuilder.CreateIndex(
                name: "IX_CompanyProfiles_DefaultWarehouseId",
                table: "CompanyProfiles",
                column: "DefaultWarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_Suppliers_Code",
                table: "Suppliers",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Warehouses_Code",
                table: "Warehouses",
                column: "Code",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_CompanyProfiles_Warehouses_DefaultWarehouseId",
                table: "CompanyProfiles",
                column: "DefaultWarehouseId",
                principalTable: "Warehouses",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_JournalLines_Suppliers_SupplierId",
                table: "JournalLines",
                column: "SupplierId",
                principalTable: "Suppliers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CompanyProfiles_Warehouses_DefaultWarehouseId",
                table: "CompanyProfiles");

            migrationBuilder.DropForeignKey(
                name: "FK_JournalLines_Suppliers_SupplierId",
                table: "JournalLines");

            migrationBuilder.DropTable(
                name: "Suppliers");

            migrationBuilder.DropTable(
                name: "Warehouses");

            migrationBuilder.DropIndex(
                name: "IX_JournalLines_SupplierId",
                table: "JournalLines");

            migrationBuilder.DropIndex(
                name: "IX_CompanyProfiles_DefaultWarehouseId",
                table: "CompanyProfiles");

            migrationBuilder.DropColumn(
                name: "PurchasePrice",
                table: "ProductUnits");

            migrationBuilder.DropColumn(
                name: "CostPrice",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "CostUpdateMethod",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "InventoryControl",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "InventoryValuation",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "DefaultWarehouseId",
                table: "CompanyProfiles");
        }
    }
}
