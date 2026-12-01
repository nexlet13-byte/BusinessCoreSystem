using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSalesSlipDates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "RecognitionBasis",
                table: "SalesSlips",
                type: "int",
                nullable: false,
                comment: "計上基準（1=出荷日、2=検収、3=売上日（起票日）、4=納品日）",
                oldClrType: typeof(int),
                oldType: "int",
                oldComment: "計上基準（1=出荷基準、2=検収基準）");

            migrationBuilder.AddColumn<DateOnly>(
                name: "BillingDate",
                table: "SalesSlips",
                type: "date",
                nullable: true,
                comment: "請求日（締めの対象を決める）");

            migrationBuilder.AddColumn<DateOnly>(
                name: "DeliveryDate",
                table: "SalesSlips",
                type: "date",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1),
                comment: "納品日");

            migrationBuilder.AddColumn<DateOnly>(
                name: "IssueDate",
                table: "SalesSlips",
                type: "date",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1),
                comment: "起票日");

            migrationBuilder.AlterColumn<int>(
                name: "RevenueRecognitionBasis",
                table: "Customers",
                type: "int",
                nullable: false,
                comment: "売上計上基準（1=出荷日、2=検収、3=売上日（起票日）、4=納品日）",
                oldClrType: typeof(int),
                oldType: "int",
                oldComment: "売上計上基準（1=出荷基準、2=検収基準）");

            migrationBuilder.CreateIndex(
                name: "IX_SalesSlips_BillingDate",
                table: "SalesSlips",
                column: "BillingDate");

            // Existing slips: issued and delivered on the shipment date, billed by the sales date.
            migrationBuilder.Sql(
                "EXEC(N'UPDATE SalesSlips SET IssueDate = ShipmentDate, DeliveryDate = ShipmentDate, BillingDate = SalesDate;');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SalesSlips_BillingDate",
                table: "SalesSlips");

            migrationBuilder.DropColumn(
                name: "BillingDate",
                table: "SalesSlips");

            migrationBuilder.DropColumn(
                name: "DeliveryDate",
                table: "SalesSlips");

            migrationBuilder.DropColumn(
                name: "IssueDate",
                table: "SalesSlips");

            migrationBuilder.AlterColumn<int>(
                name: "RecognitionBasis",
                table: "SalesSlips",
                type: "int",
                nullable: false,
                comment: "計上基準（1=出荷基準、2=検収基準）",
                oldClrType: typeof(int),
                oldType: "int",
                oldComment: "計上基準（1=出荷日、2=検収、3=売上日（起票日）、4=納品日）");

            migrationBuilder.AlterColumn<int>(
                name: "RevenueRecognitionBasis",
                table: "Customers",
                type: "int",
                nullable: false,
                comment: "売上計上基準（1=出荷基準、2=検収基準）",
                oldClrType: typeof(int),
                oldType: "int",
                oldComment: "売上計上基準（1=出荷日、2=検収、3=売上日（起票日）、4=納品日）");
        }
    }
}
