using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddJournalSourceType : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "SourceType",
                table: "JournalEntries",
                type: "int",
                nullable: false,
                defaultValue: 0,
                comment: "仕訳の種別（1=売上、2=入金、3=締めの調整、4=開始残高、5=引当金の開始残高、6=引当金の繰入・戻入）");

            // 既存の仕訳は、業務の表からの結び付きで種別を埋める（取消の赤仕訳も、元と同じ種別）。
            // 追加した列は同じバッチでは参照できないため、動的SQLで更新する。
            migrationBuilder.Sql(
                """
                EXEC(N'
                UPDATE j SET SourceType = 1 FROM JournalEntries AS j WHERE EXISTS (SELECT 1 FROM SalesSlips AS t WHERE t.JournalEntryId = j.Id) AND j.SourceType = 0;
                UPDATE j SET SourceType = 2 FROM JournalEntries AS j WHERE EXISTS (SELECT 1 FROM Receipts AS t WHERE t.JournalEntryId = j.Id) AND j.SourceType = 0;
                UPDATE j SET SourceType = 3 FROM JournalEntries AS j
                    WHERE EXISTS (SELECT 1 FROM Invoices AS t WHERE t.JournalEntryId = j.Id OR t.CancelJournalEntryId = j.Id) AND j.SourceType = 0;
                UPDATE j SET SourceType = 4 FROM JournalEntries AS j
                    WHERE EXISTS (SELECT 1 FROM OpeningBalances AS t WHERE t.JournalEntryId = j.Id OR t.CancelJournalEntryId = j.Id) AND j.SourceType = 0;
                UPDATE j SET SourceType = 5 FROM JournalEntries AS j
                    WHERE EXISTS (SELECT 1 FROM AllowanceOpeningBalances AS t WHERE t.JournalEntryId = j.Id OR t.CancelJournalEntryId = j.Id) AND j.SourceType = 0;
                UPDATE j SET SourceType = 6 FROM JournalEntries AS j
                    WHERE EXISTS (SELECT 1 FROM AllowanceProvisions AS t WHERE t.JournalEntryId = j.Id OR t.CancelJournalEntryId = j.Id) AND j.SourceType = 0;
                ');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SourceType",
                table: "JournalEntries");
        }
    }
}
