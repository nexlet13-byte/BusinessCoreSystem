using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSupplierSubledger : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MonthlyBalances_AccountId_CustomerId_MonthStart",
                table: "MonthlyBalances");

            migrationBuilder.AlterTable(
                name: "MonthlyBalances",
                comment: "月次残高（月×勘定科目×補助（得意先・仕入先）の借方計・貸方計。仕訳から求められる集計）",
                oldComment: "月次残高（月×勘定科目×補助の得意先の借方計・貸方計。仕訳から求められる集計）");

            migrationBuilder.AddColumn<int>(
                name: "SupplierId",
                table: "MonthlyBalances",
                type: "int",
                nullable: false,
                defaultValue: 0,
                comment: "補助の仕入先（0=補助なし）");

            migrationBuilder.AddColumn<int>(
                name: "SupplierId",
                table: "JournalLines",
                type: "int",
                nullable: true,
                comment: "補助（仕入先）");

            migrationBuilder.CreateIndex(
                name: "IX_MonthlyBalances_AccountId_CustomerId_SupplierId_MonthStart",
                table: "MonthlyBalances",
                columns: new[] { "AccountId", "CustomerId", "SupplierId", "MonthStart" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_MonthlyBalances_OneSubledger",
                table: "MonthlyBalances",
                sql: "[CustomerId] = 0 OR [SupplierId] = 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_JournalLines_OneSubledger",
                table: "JournalLines",
                sql: "[CustomerId] IS NULL OR [SupplierId] IS NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_JournalLines_SupplierId",
                table: "JournalLines",
                sql: "[SupplierId] IS NULL OR [SupplierId] > 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MonthlyBalances_AccountId_CustomerId_SupplierId_MonthStart",
                table: "MonthlyBalances");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MonthlyBalances_OneSubledger",
                table: "MonthlyBalances");

            migrationBuilder.DropCheckConstraint(
                name: "CK_JournalLines_OneSubledger",
                table: "JournalLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_JournalLines_SupplierId",
                table: "JournalLines");

            migrationBuilder.DropColumn(
                name: "SupplierId",
                table: "MonthlyBalances");

            migrationBuilder.DropColumn(
                name: "SupplierId",
                table: "JournalLines");

            migrationBuilder.AlterTable(
                name: "MonthlyBalances",
                comment: "月次残高（月×勘定科目×補助の得意先の借方計・貸方計。仕訳から求められる集計）",
                oldComment: "月次残高（月×勘定科目×補助（得意先・仕入先）の借方計・貸方計。仕訳から求められる集計）");

            // 仕入先の列がなくなると、(科目, 得意先, 月) が重なる行ができる。月次残高は仕訳から作り直せる集計なので、
            // 列を消したあとの仕訳（この時点では仕入先の列がない）から作り直す。仕訳明細の仕入先の値は失われる。
            migrationBuilder.Sql("DELETE FROM [MonthlyBalances];");
            migrationBuilder.Sql(MonthlyBalanceMigration.BackfillSql);

            migrationBuilder.CreateIndex(
                name: "IX_MonthlyBalances_AccountId_CustomerId_MonthStart",
                table: "MonthlyBalances",
                columns: new[] { "AccountId", "CustomerId", "MonthStart" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);
        }
    }
}
