using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAllowanceOpeningBalance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AllowanceOpeningBalances",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CutoverDate = table.Column<DateOnly>(type: "date", nullable: false, comment: "切替日（月末）"),
                    Amount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "引き継ぐ貸倒引当金の残高"),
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
                    table.PrimaryKey("PK_AllowanceOpeningBalances", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AllowanceOpeningBalances_JournalEntries_CancelJournalEntryId",
                        column: x => x.CancelJournalEntryId,
                        principalTable: "JournalEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AllowanceOpeningBalances_JournalEntries_JournalEntryId",
                        column: x => x.JournalEntryId,
                        principalTable: "JournalEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                },
                comment: "貸倒引当金の開始残高（前のシステムから引き継ぐ残高。会社全体で1つ）");

            migrationBuilder.CreateIndex(
                name: "IX_AllowanceOpeningBalances_Active",
                table: "AllowanceOpeningBalances",
                column: "Status",
                unique: true,
                filter: "[Status] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_AllowanceOpeningBalances_CancelJournalEntryId",
                table: "AllowanceOpeningBalances",
                column: "CancelJournalEntryId",
                unique: true,
                filter: "[CancelJournalEntryId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AllowanceOpeningBalances_JournalEntryId",
                table: "AllowanceOpeningBalances",
                column: "JournalEntryId",
                unique: true,
                filter: "[JournalEntryId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AllowanceOpeningBalances");
        }
    }
}
