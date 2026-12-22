using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// 月次残高のテーブルを作り、今ある仕訳から月次残高を作る（<see cref="MonthlyBalanceMigration.BackfillSql"/>）。
    /// 件数が多いと時間がかかる（起動時の移行は 30 分のタイムアウト）。登録を止めた状態で移行する。
    /// 移行の内容は変わらないものなので、<see cref="MonthlyBalanceMigration.BackfillSql"/> は、あとから書き換えない。
    /// </summary>
    public partial class AddMonthlyBalances : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MonthlyBalances",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    MonthStart = table.Column<DateOnly>(type: "date", nullable: false, comment: "月初の日付（毎月1日）"),
                    AccountId = table.Column<int>(type: "int", nullable: false, comment: "勘定科目"),
                    CustomerId = table.Column<int>(type: "int", nullable: false, comment: "補助の得意先（0=補助なし）"),
                    Debit = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "その月の借方の合計（赤仕訳のマイナスを含む）"),
                    Credit = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "その月の貸方の合計（赤仕訳のマイナスを含む）")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MonthlyBalances", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.CheckConstraint("CK_MonthlyBalances_MonthStart", "DAY([MonthStart]) = 1");
                    table.ForeignKey(
                        name: "FK_MonthlyBalances_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                },
                comment: "月次残高（月×勘定科目×補助の得意先の借方計・貸方計。仕訳から求められる集計）");

            migrationBuilder.CreateIndex(
                name: "IX_MonthlyBalances_AccountId_CustomerId_MonthStart",
                table: "MonthlyBalances",
                columns: new[] { "AccountId", "CustomerId", "MonthStart" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.Sql(MonthlyBalanceMigration.BackfillSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MonthlyBalances");
        }
    }
}
