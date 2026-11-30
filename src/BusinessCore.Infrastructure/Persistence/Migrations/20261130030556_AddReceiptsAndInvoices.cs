using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddReceiptsAndInvoices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SalesSlips_BillingCustomerId",
                table: "SalesSlips");

            migrationBuilder.CreateSequence(
                name: "InvoiceNumbers");

            migrationBuilder.CreateSequence(
                name: "ReceiptNumbers");

            migrationBuilder.AddColumn<int>(
                name: "InvoiceId",
                table: "SalesSlips",
                type: "int",
                nullable: true,
                comment: "請求した請求書（null=未請求）");

            migrationBuilder.CreateTable(
                name: "Invoices",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    InvoiceNumber = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false, comment: "請求番号"),
                    CustomerId = table.Column<int>(type: "int", nullable: false, comment: "請求先"),
                    ClosingDate = table.Column<DateOnly>(type: "date", nullable: false, comment: "締日"),
                    PeriodFrom = table.Column<DateOnly>(type: "date", nullable: true, comment: "締め期間の開始日（null=初回）"),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: false, comment: "入金予定日"),
                    IsPerTransaction = table.Column<bool>(type: "bit", nullable: false, comment: "都度締め"),
                    Status = table.Column<int>(type: "int", nullable: false, comment: "状態（1=発行、9=締め取消）"),
                    PreviousAmount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "前回請求額"),
                    ReceiptAmount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "入金額"),
                    SalesAmount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "今回売上額（税抜）"),
                    TaxAmount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "今回の消費税"),
                    TaxAdjustment = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "消費税の調整額"),
                    TaxBasis = table.Column<int>(type: "int", nullable: false, comment: "消費税の根拠（1=請求単位、2=伝票単位、3=その他）"),
                    JournalEntryId = table.Column<int>(type: "int", nullable: true, comment: "消費税の調整仕訳"),
                    CancelJournalEntryId = table.Column<int>(type: "int", nullable: true, comment: "締め取消の赤仕訳"),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Invoices", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Invoices_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Invoices_JournalEntries_CancelJournalEntryId",
                        column: x => x.CancelJournalEntryId,
                        principalTable: "JournalEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Invoices_JournalEntries_JournalEntryId",
                        column: x => x.JournalEntryId,
                        principalTable: "JournalEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                },
                comment: "請求書");

            migrationBuilder.CreateTable(
                name: "InvoiceTaxes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    InvoiceId = table.Column<int>(type: "int", nullable: false),
                    TaxCategory = table.Column<int>(type: "int", nullable: false),
                    TaxRate = table.Column<decimal>(type: "decimal(5,4)", precision: 5, scale: 4, nullable: false, comment: "税率（0.1=10%）"),
                    AmountExcludingTax = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                    TaxAmount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InvoiceTaxes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InvoiceTaxes_Invoices_InvoiceId",
                        column: x => x.InvoiceId,
                        principalTable: "Invoices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                },
                comment: "請求書の税率ごとの消費税");

            migrationBuilder.CreateTable(
                name: "Receipts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ReceiptNumber = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false, comment: "入金番号"),
                    CustomerId = table.Column<int>(type: "int", nullable: false, comment: "請求先"),
                    ReceiptDate = table.Column<DateOnly>(type: "date", nullable: false, comment: "入金日"),
                    Method = table.Column<int>(type: "int", nullable: false, comment: "回収方法（1=振込、2=現金、3=受取手形、4=電子記録債権）"),
                    Amount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "受取金額（取消はマイナス）"),
                    Fee = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "差し引かれた振込手数料"),
                    Note = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    ReversalOfId = table.Column<int>(type: "int", nullable: true, comment: "取消の場合の元の入金"),
                    IsReversed = table.Column<bool>(type: "bit", nullable: false, comment: "取り消された"),
                    InvoiceId = table.Column<int>(type: "int", nullable: true, comment: "この入金を載せた請求書"),
                    JournalEntryId = table.Column<int>(type: "int", nullable: true, comment: "入金の仕訳"),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Receipts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Receipts_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Receipts_Invoices_InvoiceId",
                        column: x => x.InvoiceId,
                        principalTable: "Invoices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Receipts_JournalEntries_JournalEntryId",
                        column: x => x.JournalEntryId,
                        principalTable: "JournalEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Receipts_Receipts_ReversalOfId",
                        column: x => x.ReversalOfId,
                        principalTable: "Receipts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                },
                comment: "入金");

            migrationBuilder.CreateIndex(
                name: "IX_SalesSlips_BillingCustomerId_InvoiceId",
                table: "SalesSlips",
                columns: new[] { "BillingCustomerId", "InvoiceId" });

            migrationBuilder.CreateIndex(
                name: "IX_SalesSlips_InvoiceId",
                table: "SalesSlips",
                column: "InvoiceId");

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_CancelJournalEntryId",
                table: "Invoices",
                column: "CancelJournalEntryId",
                unique: true,
                filter: "[CancelJournalEntryId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_CustomerId_ClosingDate",
                table: "Invoices",
                columns: new[] { "CustomerId", "ClosingDate" },
                unique: true,
                filter: "[Status] = 1 AND [IsPerTransaction] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_InvoiceNumber",
                table: "Invoices",
                column: "InvoiceNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_JournalEntryId",
                table: "Invoices",
                column: "JournalEntryId",
                unique: true,
                filter: "[JournalEntryId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceTaxes_InvoiceId_TaxCategory_TaxRate",
                table: "InvoiceTaxes",
                columns: new[] { "InvoiceId", "TaxCategory", "TaxRate" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Receipts_CustomerId_ReceiptDate",
                table: "Receipts",
                columns: new[] { "CustomerId", "ReceiptDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Receipts_InvoiceId",
                table: "Receipts",
                column: "InvoiceId");

            migrationBuilder.CreateIndex(
                name: "IX_Receipts_JournalEntryId",
                table: "Receipts",
                column: "JournalEntryId",
                unique: true,
                filter: "[JournalEntryId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Receipts_ReceiptNumber",
                table: "Receipts",
                column: "ReceiptNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Receipts_ReversalOfId",
                table: "Receipts",
                column: "ReversalOfId",
                unique: true,
                filter: "[ReversalOfId] IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_SalesSlips_Invoices_InvoiceId",
                table: "SalesSlips",
                column: "InvoiceId",
                principalTable: "Invoices",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_SalesSlips_Invoices_InvoiceId",
                table: "SalesSlips");

            migrationBuilder.DropTable(
                name: "InvoiceTaxes");

            migrationBuilder.DropTable(
                name: "Receipts");

            migrationBuilder.DropTable(
                name: "Invoices");

            migrationBuilder.DropIndex(
                name: "IX_SalesSlips_BillingCustomerId_InvoiceId",
                table: "SalesSlips");

            migrationBuilder.DropIndex(
                name: "IX_SalesSlips_InvoiceId",
                table: "SalesSlips");

            migrationBuilder.DropColumn(
                name: "InvoiceId",
                table: "SalesSlips");

            migrationBuilder.DropSequence(
                name: "InvoiceNumbers");

            migrationBuilder.DropSequence(
                name: "ReceiptNumbers");

            migrationBuilder.CreateIndex(
                name: "IX_SalesSlips_BillingCustomerId",
                table: "SalesSlips",
                column: "BillingCustomerId");
        }
    }
}
