using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddClosingSchedule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Customers_ClosingDay",
                table: "Customers");

            migrationBuilder.AddColumn<string>(
                name: "ClosingDayValues",
                table: "Customers",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "[]",
                comment: "締日の一覧（1-28、99=末日）");

            migrationBuilder.AddColumn<int>(
                name: "ClosingType",
                table: "Customers",
                type: "int",
                nullable: false,
                defaultValue: 1,
                comment: "締め方（1=日付締め、2=都度締め）");

            migrationBuilder.AddColumn<int>(
                name: "PaymentDaysAfter",
                table: "Customers",
                type: "int",
                nullable: false,
                defaultValue: 0,
                comment: "締日からの日数");

            migrationBuilder.AddColumn<int>(
                name: "PaymentTerm",
                table: "Customers",
                type: "int",
                nullable: false,
                defaultValue: 1,
                comment: "入金予定の決め方（1=月と日、2=締日からの日数）");

            // Carry over the registered closing day before removing the old column.
            migrationBuilder.Sql(
                "EXEC(N'UPDATE Customers SET ClosingDayValues = CONCAT(''['', ClosingDayValue, '']'');');");

            migrationBuilder.DropColumn(
                name: "ClosingDayValue",
                table: "Customers");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ClosingDayValues",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "ClosingType",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "PaymentDaysAfter",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "PaymentTerm",
                table: "Customers");

            migrationBuilder.AddColumn<int>(
                name: "ClosingDayValue",
                table: "Customers",
                type: "int",
                nullable: false,
                defaultValue: 0,
                comment: "締日（1-28、99=末日）");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Customers_ClosingDay",
                table: "Customers",
                sql: "[ClosingDayValue] BETWEEN 1 AND 28 OR [ClosingDayValue] = 99");
        }
    }
}
