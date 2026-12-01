using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddReceiptLines : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "Total",
                table: "Receipts",
                type: "decimal(18,0)",
                precision: 18,
                scale: 0,
                nullable: false,
                defaultValue: 0m,
                comment: "消し込む売掛金の合計（取消はマイナス）");

            migrationBuilder.CreateTable(
                name: "ReceiptLines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ReceiptId = table.Column<int>(type: "int", nullable: false),
                    LineNo = table.Column<int>(type: "int", nullable: false),
                    Behavior = table.Column<int>(type: "int", nullable: false, comment: "扱い（11=現金、12=振込、13=小切手、14=手形、15=電子記録債権、16=相殺、17=手数料、18=値引き、19=売上割引、20=差額、21=前受金充当）"),
                    CategoryName = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, comment: "区分名"),
                    Amount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "消し込む金額（取消はマイナス）"),
                    TaxCategory = table.Column<int>(type: "int", nullable: true, comment: "値引き・売上割引の税区分"),
                    TaxAmount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "金額に含まれる消費税"),
                    Note = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReceiptLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ReceiptLines_Receipts_ReceiptId",
                        column: x => x.ReceiptId,
                        principalTable: "Receipts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                },
                comment: "入金明細");

            migrationBuilder.CreateIndex(
                name: "IX_ReceiptLines_ReceiptId_LineNo",
                table: "ReceiptLines",
                columns: new[] { "ReceiptId", "LineNo" },
                unique: true);

            // Move the registered receipts (one method and a bank fee) into lines before removing the old columns.
            // Behaviors: 11 cash, 12 transfer, 14 note, 15 electronic record, 17 bank fee.
            migrationBuilder.Sql(
                """
                EXEC(N'
                UPDATE Receipts SET Total = Amount + Fee;

                INSERT INTO ReceiptLines (ReceiptId, [LineNo], Behavior, CategoryName, Amount, TaxAmount)
                SELECT Id, 1,
                       CASE Method WHEN 2 THEN 11 WHEN 3 THEN 14 WHEN 4 THEN 15 ELSE 12 END,
                       CASE Method WHEN 2 THEN N''現金'' WHEN 3 THEN N''手形'' WHEN 4 THEN N''電子記録債権'' ELSE N''振込'' END,
                       Amount, 0
                FROM Receipts WHERE Amount <> 0;

                INSERT INTO ReceiptLines (ReceiptId, [LineNo], Behavior, CategoryName, Amount, TaxAmount)
                SELECT Id, CASE WHEN Amount <> 0 THEN 2 ELSE 1 END, 17, N''手数料'', Fee, 0
                FROM Receipts WHERE Fee <> 0;
                ');
                """);

            migrationBuilder.DropColumn(
                name: "Amount",
                table: "Receipts");

            migrationBuilder.DropColumn(
                name: "Fee",
                table: "Receipts");

            migrationBuilder.DropColumn(
                name: "Method",
                table: "Receipts");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ReceiptLines");

            migrationBuilder.DropColumn(
                name: "Total",
                table: "Receipts");

            migrationBuilder.AddColumn<decimal>(
                name: "Amount",
                table: "Receipts",
                type: "decimal(18,0)",
                precision: 18,
                nullable: false,
                defaultValue: 0m,
                comment: "受取金額（取消はマイナス）");

            migrationBuilder.AddColumn<decimal>(
                name: "Fee",
                table: "Receipts",
                type: "decimal(18,0)",
                precision: 18,
                nullable: false,
                defaultValue: 0m,
                comment: "差し引かれた振込手数料");

            migrationBuilder.AddColumn<int>(
                name: "Method",
                table: "Receipts",
                type: "int",
                nullable: false,
                defaultValue: 0,
                comment: "回収方法（1=振込、2=現金、3=受取手形、4=電子記録債権）");
        }
    }
}
