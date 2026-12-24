using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddUnmatchedReceipts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CustomerPayerAliases",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<int>(type: "int", nullable: false, comment: "請求先"),
                    PayerName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, comment: "振込人名（銀行の明細のとおり。表示用）"),
                    NormalizedName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, comment: "正規化した振込人名（一意）"),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerPayerAliases", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CustomerPayerAliases_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                },
                comment: "振込名義（人が確定した、振込人名と請求先の組）");

            migrationBuilder.CreateTable(
                name: "UnmatchedReceipts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SubmissionToken = table.Column<Guid>(type: "uniqueidentifier", nullable: false, comment: "送信番号（入金明細1行ごとの固定の番号。確定のとき、入金の送信番号にも使う）"),
                    Source = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, comment: "取込元の識別（銀行・口座・ファイル）"),
                    LineNo = table.Column<int>(type: "int", nullable: false, comment: "取込元のファイルの行番号"),
                    ReceiptDate = table.Column<DateOnly>(type: "date", nullable: false, comment: "入金日"),
                    Amount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "入金額"),
                    PayerName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, comment: "振込人名（銀行の明細のとおり）"),
                    NormalizedName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, comment: "正規化した振込人名"),
                    CandidateCustomerId = table.Column<int>(type: "int", nullable: true, comment: "候補の請求先（特定できなければ空）"),
                    BankAccountId = table.Column<int>(type: "int", nullable: true, comment: "入金先の自社の銀行口座"),
                    Reason = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, comment: "預けた理由"),
                    Status = table.Column<int>(type: "int", nullable: false, comment: "状態（1=未確定、2=確定、3=却下）"),
                    ReceiptId = table.Column<int>(type: "int", nullable: true, comment: "確定して登録した入金"),
                    ProcessedAt = table.Column<DateTime>(type: "datetime2", nullable: true, comment: "確定・却下した日時（UTC）"),
                    ProcessedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true, comment: "確定・却下したユーザー"),
                    Note = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true, comment: "却下の理由"),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UnmatchedReceipts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_UnmatchedReceipts_BankAccounts_BankAccountId",
                        column: x => x.BankAccountId,
                        principalTable: "BankAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_UnmatchedReceipts_Customers_CandidateCustomerId",
                        column: x => x.CandidateCustomerId,
                        principalTable: "Customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_UnmatchedReceipts_Receipts_ReceiptId",
                        column: x => x.ReceiptId,
                        principalTable: "Receipts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                },
                comment: "未消込の入金（入金消込のバッチが預けた、人が確定する銀行の入金）");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerPayerAliases_CustomerId",
                table: "CustomerPayerAliases",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerPayerAliases_NormalizedName",
                table: "CustomerPayerAliases",
                column: "NormalizedName",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_UnmatchedReceipts_BankAccountId",
                table: "UnmatchedReceipts",
                column: "BankAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_UnmatchedReceipts_CandidateCustomerId",
                table: "UnmatchedReceipts",
                column: "CandidateCustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_UnmatchedReceipts_ReceiptId",
                table: "UnmatchedReceipts",
                column: "ReceiptId",
                unique: true,
                filter: "[ReceiptId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_UnmatchedReceipts_Status_ReceiptDate",
                table: "UnmatchedReceipts",
                columns: new[] { "Status", "ReceiptDate" });

            migrationBuilder.CreateIndex(
                name: "IX_UnmatchedReceipts_SubmissionToken",
                table: "UnmatchedReceipts",
                column: "SubmissionToken",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CustomerPayerAliases");

            migrationBuilder.DropTable(
                name: "UnmatchedReceipts");
        }
    }
}
