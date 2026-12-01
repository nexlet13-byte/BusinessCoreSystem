using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddBillingAndDelivery : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DeliveryAddress",
                table: "SalesOrders",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DeliveryDestinationId",
                table: "SalesOrders",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DeliveryName",
                table: "SalesOrders",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true,
                comment: "納入先名（null=得意先に納入）");

            migrationBuilder.AddColumn<string>(
                name: "DeliveryPhone",
                table: "SalesOrders",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DeliveryPostalCode",
                table: "SalesOrders",
                type: "nvarchar(8)",
                maxLength: 8,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "BillingCustomerId",
                table: "Customers",
                type: "int",
                nullable: true,
                comment: "請求先（null=この得意先に請求）");

            migrationBuilder.CreateTable(
                name: "DeliveryDestinations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    PostalCode = table.Column<string>(type: "nvarchar(8)", maxLength: 8, nullable: true),
                    Address = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Phone = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeliveryDestinations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DeliveryDestinations_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                },
                comment: "納入先マスタ");

            migrationBuilder.CreateIndex(
                name: "IX_SalesOrders_DeliveryDestinationId",
                table: "SalesOrders",
                column: "DeliveryDestinationId");

            migrationBuilder.CreateIndex(
                name: "IX_Customers_BillingCustomerId",
                table: "Customers",
                column: "BillingCustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_DeliveryDestinations_CustomerId_Code",
                table: "DeliveryDestinations",
                columns: new[] { "CustomerId", "Code" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Customers_Customers_BillingCustomerId",
                table: "Customers",
                column: "BillingCustomerId",
                principalTable: "Customers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SalesOrders_DeliveryDestinations_DeliveryDestinationId",
                table: "SalesOrders",
                column: "DeliveryDestinationId",
                principalTable: "DeliveryDestinations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Customers_Customers_BillingCustomerId",
                table: "Customers");

            migrationBuilder.DropForeignKey(
                name: "FK_SalesOrders_DeliveryDestinations_DeliveryDestinationId",
                table: "SalesOrders");

            migrationBuilder.DropTable(
                name: "DeliveryDestinations");

            migrationBuilder.DropIndex(
                name: "IX_SalesOrders_DeliveryDestinationId",
                table: "SalesOrders");

            migrationBuilder.DropIndex(
                name: "IX_Customers_BillingCustomerId",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "DeliveryAddress",
                table: "SalesOrders");

            migrationBuilder.DropColumn(
                name: "DeliveryDestinationId",
                table: "SalesOrders");

            migrationBuilder.DropColumn(
                name: "DeliveryName",
                table: "SalesOrders");

            migrationBuilder.DropColumn(
                name: "DeliveryPhone",
                table: "SalesOrders");

            migrationBuilder.DropColumn(
                name: "DeliveryPostalCode",
                table: "SalesOrders");

            migrationBuilder.DropColumn(
                name: "BillingCustomerId",
                table: "Customers");
        }
    }
}
