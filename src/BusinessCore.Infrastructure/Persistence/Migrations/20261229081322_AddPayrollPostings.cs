using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPayrollPostings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "SourceType",
                table: "JournalEntries",
                type: "int",
                nullable: false,
                comment: "仕訳の種別（1=売上、2=入金、3=締めの調整、4=開始残高、5=引当金の開始残高、6=引当金の繰入・戻入、7=開始在庫、8=入荷、9=売上原価、10=給与）",
                oldClrType: typeof(int),
                oldType: "int",
                oldComment: "仕訳の種別（1=売上、2=入金、3=締めの調整、4=開始残高、5=引当金の開始残高、6=引当金の繰入・戻入、7=開始在庫、8=入荷、9=売上原価）");

            migrationBuilder.CreateTable(
                name: "PayrollPostings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Token = table.Column<Guid>(type: "uniqueidentifier", nullable: false, comment: "勤怠システムが付けた送信番号"),
                    Kind = table.Column<int>(type: "int", nullable: false, comment: "種類（1=給与の支給、2=預り金の納付）"),
                    Signature = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false, comment: "送信の内容を表す文字列（同じ送信番号で内容が違う再送を見分ける）"),
                    PayrollMonth = table.Column<DateOnly>(type: "date", nullable: true, comment: "対象月の初日（給与のみ）"),
                    PostingDate = table.Column<DateOnly>(type: "date", nullable: false, comment: "仕訳の日付（給与は支給日、納付は納付日）"),
                    Status = table.Column<int>(type: "int", nullable: false, comment: "状態（1=有効、9=取消）"),
                    JournalEntryId = table.Column<int>(type: "int", nullable: true, comment: "主な仕訳（給与は支給の仕訳、納付は納付の仕訳）"),
                    EmployerJournalEntryId = table.Column<int>(type: "int", nullable: true, comment: "会社負担の仕訳（給与のみ）"),
                    CancelJournalEntryId = table.Column<int>(type: "int", nullable: true, comment: "主な仕訳の取消の赤仕訳"),
                    CancelEmployerJournalEntryId = table.Column<int>(type: "int", nullable: true, comment: "会社負担の仕訳の取消の赤仕訳"),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PayrollPostings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PayrollPostings_JournalEntries_CancelEmployerJournalEntryId",
                        column: x => x.CancelEmployerJournalEntryId,
                        principalTable: "JournalEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PayrollPostings_JournalEntries_CancelJournalEntryId",
                        column: x => x.CancelJournalEntryId,
                        principalTable: "JournalEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PayrollPostings_JournalEntries_EmployerJournalEntryId",
                        column: x => x.EmployerJournalEntryId,
                        principalTable: "JournalEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PayrollPostings_JournalEntries_JournalEntryId",
                        column: x => x.JournalEntryId,
                        principalTable: "JournalEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                },
                comment: "勤怠システムから送られた給与・預り金の仕訳の記録（二重登録の防止）");

            migrationBuilder.CreateIndex(
                name: "IX_PayrollPostings_ActiveMonth",
                table: "PayrollPostings",
                column: "PayrollMonth",
                unique: true,
                filter: "[Kind] = 1 AND [Status] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_PayrollPostings_CancelEmployerJournalEntryId",
                table: "PayrollPostings",
                column: "CancelEmployerJournalEntryId",
                unique: true,
                filter: "[CancelEmployerJournalEntryId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PayrollPostings_CancelJournalEntryId",
                table: "PayrollPostings",
                column: "CancelJournalEntryId",
                unique: true,
                filter: "[CancelJournalEntryId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PayrollPostings_EmployerJournalEntryId",
                table: "PayrollPostings",
                column: "EmployerJournalEntryId",
                unique: true,
                filter: "[EmployerJournalEntryId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PayrollPostings_JournalEntryId",
                table: "PayrollPostings",
                column: "JournalEntryId",
                unique: true,
                filter: "[JournalEntryId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PayrollPostings_Token",
                table: "PayrollPostings",
                column: "Token",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PayrollPostings");

            migrationBuilder.AlterColumn<int>(
                name: "SourceType",
                table: "JournalEntries",
                type: "int",
                nullable: false,
                comment: "仕訳の種別（1=売上、2=入金、3=締めの調整、4=開始残高、5=引当金の開始残高、6=引当金の繰入・戻入、7=開始在庫、8=入荷、9=売上原価）",
                oldClrType: typeof(int),
                oldType: "int",
                oldComment: "仕訳の種別（1=売上、2=入金、3=締めの調整、4=開始残高、5=引当金の開始残高、6=引当金の繰入・戻入、7=開始在庫、8=入荷、9=売上原価、10=給与）");
        }
    }
}
