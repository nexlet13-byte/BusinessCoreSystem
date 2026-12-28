using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ChangeInventoryMovementIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_InventoryMovements_ProductId_WarehouseId_MovementDate",
                table: "InventoryMovements");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryMovements_ProductId_MovementDate_Id",
                table: "InventoryMovements",
                columns: new[] { "ProductId", "MovementDate", "Id" })
                .Annotation("SqlServer:Include", new[] { "WarehouseId", "Quantity", "Amount" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_InventoryMovements_ProductId_MovementDate_Id",
                table: "InventoryMovements");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryMovements_ProductId_WarehouseId_MovementDate",
                table: "InventoryMovements",
                columns: new[] { "ProductId", "WarehouseId", "MovementDate" });
        }
    }
}
