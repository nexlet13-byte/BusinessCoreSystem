using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDirectSalesAndAmountOverride : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "SalesOrderId",
                table: "SalesSlips",
                type: "int",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int");

            migrationBuilder.AlterColumn<string>(
                name: "CategoryName",
                table: "SalesSlipLines",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "売上",
                comment: "区分名",
                oldClrType: typeof(string),
                oldType: "nvarchar(20)",
                oldMaxLength: 20,
                oldDefaultValue: "受注",
                oldComment: "区分名");

            migrationBuilder.AddColumn<bool>(
                name: "IsAmountOverridden",
                table: "SalesSlipLines",
                type: "bit",
                nullable: false,
                defaultValue: false,
                comment: "金額を直接変えた");

            migrationBuilder.AddColumn<bool>(
                name: "IsAmountOverridden",
                table: "SalesOrderLines",
                type: "bit",
                nullable: false,
                defaultValue: false,
                comment: "金額を直接変えた");

            // Lines already on sales slips were copied from orders: name the normal category after sales.
            migrationBuilder.Sql("UPDATE SalesSlipLines SET CategoryName = N'売上' WHERE Behavior = 1 AND CategoryName = N'受注';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsAmountOverridden",
                table: "SalesSlipLines");

            migrationBuilder.DropColumn(
                name: "IsAmountOverridden",
                table: "SalesOrderLines");

            migrationBuilder.AlterColumn<int>(
                name: "SalesOrderId",
                table: "SalesSlips",
                type: "int",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "CategoryName",
                table: "SalesSlipLines",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "受注",
                comment: "区分名",
                oldClrType: typeof(string),
                oldType: "nvarchar(20)",
                oldMaxLength: 20,
                oldDefaultValue: "売上",
                oldComment: "区分名");
        }
    }
}
