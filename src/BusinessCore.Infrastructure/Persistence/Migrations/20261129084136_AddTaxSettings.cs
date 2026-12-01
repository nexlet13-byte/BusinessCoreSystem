using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTaxSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AmountRounding",
                table: "Customers",
                type: "int",
                nullable: true,
                comment: "金額の端数処理（null=会社の設定）");

            migrationBuilder.AddColumn<int>(
                name: "TaxCalculationUnit",
                table: "Customers",
                type: "int",
                nullable: true,
                comment: "消費税の計算単位（null=会社の設定）");

            migrationBuilder.AddColumn<int>(
                name: "TaxRounding",
                table: "Customers",
                type: "int",
                nullable: true,
                comment: "消費税の端数処理（null=会社の設定）");

            migrationBuilder.AddColumn<int>(
                name: "AmountRounding",
                table: "CompanyProfiles",
                type: "int",
                nullable: false,
                defaultValue: 1,
                comment: "金額の端数処理");

            migrationBuilder.AddColumn<int>(
                name: "TaxCalculationUnit",
                table: "CompanyProfiles",
                type: "int",
                nullable: false,
                defaultValue: 1,
                comment: "消費税の計算単位（1=請求、2=伝票、3=明細）");

            migrationBuilder.CreateTable(
                name: "SalesOrderTaxAdjustments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SalesOrderId = table.Column<int>(type: "int", nullable: false),
                    TaxCategory = table.Column<int>(type: "int", nullable: false),
                    TaxAmount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SalesOrderTaxAdjustments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SalesOrderTaxAdjustments_SalesOrders_SalesOrderId",
                        column: x => x.SalesOrderId,
                        principalTable: "SalesOrders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                },
                comment: "受注の消費税の手入力");

            migrationBuilder.CreateIndex(
                name: "IX_SalesOrderTaxAdjustments_SalesOrderId_TaxCategory",
                table: "SalesOrderTaxAdjustments",
                columns: new[] { "SalesOrderId", "TaxCategory" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SalesOrderTaxAdjustments");

            migrationBuilder.DropColumn(
                name: "AmountRounding",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "TaxCalculationUnit",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "TaxRounding",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "AmountRounding",
                table: "CompanyProfiles");

            migrationBuilder.DropColumn(
                name: "TaxCalculationUnit",
                table: "CompanyProfiles");
        }
    }
}
