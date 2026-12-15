using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCustomerStaff : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "StaffEmployeeId",
                table: "Customers",
                type: "int",
                nullable: true,
                comment: "営業担当者（null=担当者なし）");

            migrationBuilder.CreateIndex(
                name: "IX_Customers_StaffEmployeeId",
                table: "Customers",
                column: "StaffEmployeeId");

            migrationBuilder.AddForeignKey(
                name: "FK_Customers_Employees_StaffEmployeeId",
                table: "Customers",
                column: "StaffEmployeeId",
                principalTable: "Employees",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Customers_Employees_StaffEmployeeId",
                table: "Customers");

            migrationBuilder.DropIndex(
                name: "IX_Customers_StaffEmployeeId",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "StaffEmployeeId",
                table: "Customers");
        }
    }
}
