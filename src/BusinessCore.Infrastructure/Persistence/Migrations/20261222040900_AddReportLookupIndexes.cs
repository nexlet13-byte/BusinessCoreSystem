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

            migrationBuilder.CreateIndex(
                name: "IX_SalesSlips_BillingCustomerId_SalesDate",
                table: "SalesSlips",
                columns: new[] { "BillingCustomerId", "SalesDate" });

            migrationBuilder.CreateIndex(
                name: "IX_SalesSlips_CustomerId_SalesDate",
                table: "SalesSlips",
                columns: new[] { "CustomerId", "SalesDate" });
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

            migrationBuilder.CreateIndex(
                name: "IX_SalesSlips_CustomerId",
                table: "SalesSlips",
                column: "CustomerId");
        }
    }
}
