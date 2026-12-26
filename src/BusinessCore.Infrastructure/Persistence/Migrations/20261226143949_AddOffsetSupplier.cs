using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOffsetSupplier : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "SupplierId",
                table: "ReceiptLines",
                type: "int",
                nullable: true,
                comment: "相殺する買掛金の仕入先（相殺のみ）");

            migrationBuilder.CreateIndex(
                name: "IX_ReceiptLines_SupplierId",
                table: "ReceiptLines",
                column: "SupplierId");

            migrationBuilder.AddForeignKey(
                name: "FK_ReceiptLines_Suppliers_SupplierId",
                table: "ReceiptLines",
                column: "SupplierId",
                principalTable: "Suppliers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ReceiptLines_Suppliers_SupplierId",
                table: "ReceiptLines");

            migrationBuilder.DropIndex(
                name: "IX_ReceiptLines_SupplierId",
                table: "ReceiptLines");

            migrationBuilder.DropColumn(
                name: "SupplierId",
                table: "ReceiptLines");
        }
    }
}
