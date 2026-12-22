using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddReportLookupIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SalesSlips_CustomerId",
                table: "SalesSlips");

            migrationBuilder.DropIndex(
                name: "IX_JournalLines_AccountId",
                table: "JournalLines");

            migrationBuilder.CreateIndex(
                name: "IX_SalesSlips_BillingCustomerId_SalesDate",
                table: "SalesSlips",
                columns: new[] { "BillingCustomerId", "SalesDate" });

            migrationBuilder.CreateIndex(
                name: "IX_SalesSlips_CustomerId_SalesDate",
                table: "SalesSlips",
                columns: new[] { "CustomerId", "SalesDate" });

            migrationBuilder.CreateIndex(
                name: "IX_SalesOrders_Status_OrderDate",
                table: "SalesOrders",
                columns: new[] { "Status", "OrderDate" });

            migrationBuilder.CreateIndex(
                name: "IX_JournalLines_AccountId_CustomerId",
                table: "JournalLines",
                columns: new[] { "AccountId", "CustomerId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SalesSlips_BillingCustomerId_SalesDate",
                table: "SalesSlips");

            migrationBuilder.DropIndex(
                name: "IX_SalesSlips_CustomerId_SalesDate",
                table: "SalesSlips");

            migrationBuilder.DropIndex(
                name: "IX_SalesOrders_Status_OrderDate",
                table: "SalesOrders");

            migrationBuilder.DropIndex(
                name: "IX_JournalLines_AccountId_CustomerId",
                table: "JournalLines");

            migrationBuilder.CreateIndex(
                name: "IX_SalesSlips_CustomerId",
                table: "SalesSlips",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_JournalLines_AccountId",
                table: "JournalLines",
                column: "AccountId");
        }
    }
}
