using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddReceiptLineBankAccount : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "BankAccountId",
                table: "ReceiptLines",
                type: "int",
                nullable: true,
                comment: "振込先の自社の銀行口座（振込のみ）");

            migrationBuilder.CreateIndex(
                name: "IX_ReceiptLines_BankAccountId",
                table: "ReceiptLines",
                column: "BankAccountId");

            migrationBuilder.AddForeignKey(
                name: "FK_ReceiptLines_BankAccounts_BankAccountId",
                table: "ReceiptLines",
                column: "BankAccountId",
                principalTable: "BankAccounts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            // 当座預金は、振込の仕訳で自動的に使う科目になる（既存のデータベースも合わせる）。
            migrationBuilder.Sql("UPDATE [Accounts] SET [IsSystem] = 1 WHERE [Code] = N'1120'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("UPDATE [Accounts] SET [IsSystem] = 0 WHERE [Code] = N'1120'");

            migrationBuilder.DropForeignKey(
                name: "FK_ReceiptLines_BankAccounts_BankAccountId",
                table: "ReceiptLines");

            migrationBuilder.DropIndex(
                name: "IX_ReceiptLines_BankAccountId",
                table: "ReceiptLines");

            migrationBuilder.DropColumn(
                name: "BankAccountId",
                table: "ReceiptLines");
        }
    }
}
