using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddReceiptLineOccurredOn : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "TaxCategory",
                table: "ReceiptLines",
                type: "int",
                nullable: true,
                comment: "値引き・売上割引・貸倒れの税区分",
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true,
                oldComment: "値引き・売上割引の税区分");

            migrationBuilder.AddColumn<DateOnly>(
                name: "OccurredOn",
                table: "ReceiptLines",
                type: "date",
                nullable: true,
                comment: "貸倒れにした売掛金の発生日（貸倒れのみ）");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "OccurredOn",
                table: "ReceiptLines");

            migrationBuilder.AlterColumn<int>(
                name: "TaxCategory",
                table: "ReceiptLines",
                type: "int",
                nullable: true,
                comment: "値引き・売上割引の税区分",
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true,
                oldComment: "値引き・売上割引・貸倒れの税区分");
        }
    }
}
