using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOpeningBalances : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "MigrationFrom",
                table: "Invoices",
                type: "date",
                nullable: true,
                comment: "移行前の期間の開始日");

            migrationBuilder.AddColumn<decimal>(
                name: "MigrationReceipts",
                table: "Invoices",
                type: "decimal(18,0)",
                precision: 18,
                scale: 0,
                nullable: false,
                defaultValue: 0m,
                comment: "移行前の入金（入金額に含む）");

            migrationBuilder.AddColumn<decimal>(
                name: "MigrationSales",
                table: "Invoices",
                type: "decimal(18,0)",
                precision: 18,
                scale: 0,
                nullable: false,
                defaultValue: 0m,
                comment: "移行前の売上（税込。今回売上額に含む）");

            migrationBuilder.AddColumn<DateOnly>(
                name: "MigrationTo",
                table: "Invoices",
                type: "date",
                nullable: true,
                comment: "移行前の期間の終了日");

            migrationBuilder.CreateTable(
                name: "OpeningBalances",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<int>(type: "int", nullable: false, comment: "請求先"),
                    ClosingDate = table.Column<DateOnly>(type: "date", nullable: false, comment: "基準日（前のシステムで最後に締めた日）"),
                    CutoverDate = table.Column<DateOnly>(type: "date", nullable: false, comment: "切替日（月末）"),
                    BillingBalance = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "請求残高"),
                    ReceivedAfterClosing = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "基準日の翌日から切替日までの入金"),
                    MonthEndBalance = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "月末残高"),
                    Status = table.Column<int>(type: "int", nullable: false, comment: "状態（1=有効、9=取消）"),
                    JournalEntryId = table.Column<int>(type: "int", nullable: true, comment: "開始残高の仕訳"),
                    CancelJournalEntryId = table.Column<int>(type: "int", nullable: true, comment: "取消の赤仕訳"),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OpeningBalances", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OpeningBalances_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OpeningBalances_JournalEntries_CancelJournalEntryId",
                        column: x => x.CancelJournalEntryId,
                        principalTable: "JournalEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OpeningBalances_JournalEntries_JournalEntryId",
                        column: x => x.JournalEntryId,
                        principalTable: "JournalEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                },
                comment: "得意先の開始残高");

            migrationBuilder.CreateIndex(
                name: "IX_OpeningBalances_CancelJournalEntryId",
                table: "OpeningBalances",
                column: "CancelJournalEntryId",
                unique: true,
                filter: "[CancelJournalEntryId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_OpeningBalances_CustomerId",
                table: "OpeningBalances",
                column: "CustomerId",
                unique: true,
                filter: "[Status] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_OpeningBalances_JournalEntryId",
                table: "OpeningBalances",
                column: "JournalEntryId",
                unique: true,
                filter: "[JournalEntryId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OpeningBalances");

            migrationBuilder.DropColumn(
                name: "MigrationFrom",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "MigrationReceipts",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "MigrationSales",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "MigrationTo",
                table: "Invoices");
        }
    }
}
