using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCashCustomer : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<DateOnly>(
                name: "BillingDate",
                table: "SalesSlips",
                type: "date",
                nullable: true,
                comment: "請求日（締めの対象を決める。現金売りは null）",
                oldClrType: typeof(DateOnly),
                oldType: "date",
                oldNullable: true,
                oldComment: "請求日（締めの対象を決める）");

            migrationBuilder.AddColumn<bool>(
                name: "IsCashSale",
                table: "SalesSlips",
                type: "bit",
                nullable: false,
                defaultValue: false,
                comment: "現金売り（現金の得意先の売上。請求日を付けず、売上と同時に現金の入金を登録する）");

            migrationBuilder.AddColumn<int>(
                name: "SalesSlipId",
                table: "Receipts",
                type: "int",
                nullable: true,
                comment: "現金売りの売上伝票（売上と同時に登録した入金。手で登録した入金は null）");

            migrationBuilder.AddColumn<int>(
                name: "SettlementType",
                table: "Customers",
                type: "int",
                nullable: false,
                defaultValue: 1,
                comment: "取引区分（1=掛け、2=現金）");

            migrationBuilder.CreateIndex(
                name: "IX_Receipts_SalesSlipId",
                table: "Receipts",
                column: "SalesSlipId");

            migrationBuilder.AddForeignKey(
                name: "FK_Receipts_SalesSlips_SalesSlipId",
                table: "Receipts",
                column: "SalesSlipId",
                principalTable: "SalesSlips",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Receipts_SalesSlips_SalesSlipId",
                table: "Receipts");

            migrationBuilder.DropIndex(
                name: "IX_Receipts_SalesSlipId",
                table: "Receipts");

            migrationBuilder.DropColumn(
                name: "IsCashSale",
                table: "SalesSlips");

            migrationBuilder.DropColumn(
                name: "SalesSlipId",
                table: "Receipts");

            migrationBuilder.DropColumn(
                name: "SettlementType",
                table: "Customers");

            migrationBuilder.AlterColumn<DateOnly>(
                name: "BillingDate",
                table: "SalesSlips",
                type: "date",
                nullable: true,
                comment: "請求日（締めの対象を決める）",
                oldClrType: typeof(DateOnly),
                oldType: "date",
                oldNullable: true,
                oldComment: "請求日（締めの対象を決める。現金売りは null）");
        }
    }
}
