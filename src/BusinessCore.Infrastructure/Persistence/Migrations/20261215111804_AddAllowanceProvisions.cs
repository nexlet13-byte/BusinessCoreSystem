using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAllowanceProvisions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AllowanceProvisions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AsOfDate = table.Column<DateOnly>(type: "date", nullable: false, comment: "対象の月末"),
                    RateCurrent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false, comment: "当月の率（%）"),
                    RateOneMonth = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false, comment: "1か月前の率（%）"),
                    RateTwoMonths = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false, comment: "2か月前の率（%）"),
                    RateThreeMonthsOrMore = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false, comment: "3か月以上前の率（%）"),
                    TargetCurrent = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "当月の対象の売掛金"),
                    TargetOneMonth = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "1か月前の対象の売掛金"),
                    TargetTwoMonths = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "2か月前の対象の売掛金"),
                    TargetThreeMonthsOrMore = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "3か月以上前の対象の売掛金"),
                    RequiredAmount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "必要額"),
                    BalanceBefore = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "設定前の貸倒引当金の残高"),
                    Adjustment = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "差額（プラスは繰入、マイナスは戻入）"),
                    Status = table.Column<int>(type: "int", nullable: false, comment: "状態（1=有効、9=取消）"),
                    JournalEntryId = table.Column<int>(type: "int", nullable: true, comment: "設定の仕訳"),
                    CancelJournalEntryId = table.Column<int>(type: "int", nullable: true, comment: "取消の赤仕訳"),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AllowanceProvisions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AllowanceProvisions_JournalEntries_CancelJournalEntryId",
                        column: x => x.CancelJournalEntryId,
                        principalTable: "JournalEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AllowanceProvisions_JournalEntries_JournalEntryId",
                        column: x => x.JournalEntryId,
                        principalTable: "JournalEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                },
                comment: "貸倒引当金の設定（差額補充法）");

            migrationBuilder.CreateIndex(
                name: "IX_AllowanceProvisions_AsOfDate",
                table: "AllowanceProvisions",
                column: "AsOfDate",
                unique: true,
                filter: "[Status] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_AllowanceProvisions_CancelJournalEntryId",
                table: "AllowanceProvisions",
                column: "CancelJournalEntryId",
                unique: true,
                filter: "[CancelJournalEntryId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AllowanceProvisions_JournalEntryId",
                table: "AllowanceProvisions",
                column: "JournalEntryId",
                unique: true,
                filter: "[JournalEntryId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AllowanceProvisions");
        }
    }
}
