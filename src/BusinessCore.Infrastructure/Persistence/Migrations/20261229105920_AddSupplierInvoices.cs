using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSupplierInvoices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence(
                name: "SupplierInvoiceNumbers");

            migrationBuilder.AddColumn<int>(
                name: "SupplierInvoiceId",
                table: "Receivings",
                type: "int",
                nullable: true,
                comment: "仕入を確定した請求書（空なら未仕入。請求書の取消で空に戻る）");

            migrationBuilder.CreateTable(
                name: "SupplierInvoices",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    InvoiceNumber = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false, comment: "社内の請求書番号"),
                    SupplierId = table.Column<int>(type: "int", nullable: false, comment: "仕入先"),
                    SupplierInvoiceNumber = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false, comment: "仕入先が付けた請求書番号"),
                    InvoiceDate = table.Column<DateOnly>(type: "date", nullable: false, comment: "請求日（確定の仕訳の日付）"),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: false, comment: "支払期日"),
                    Note = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true, comment: "備考"),
                    TaxRounding = table.Column<int>(type: "int", nullable: false, comment: "確定時点の消費税の端数処理（1=切捨、2=四捨五入、3=切上）"),
                    AmountRounding = table.Column<int>(type: "int", nullable: false, comment: "確定時点の金額の端数処理（1=切捨、2=四捨五入、3=切上）"),
                    Status = table.Column<int>(type: "int", nullable: false, comment: "状態（1=確定、9=取消）"),
                    ProvisionalTaxAmount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "突き合わせた入荷の暫定の消費税の合計"),
                    JournalEntryId = table.Column<int>(type: "int", nullable: true, comment: "確定の仕訳（請求額と暫定額に差がなければ空）"),
                    CancelJournalEntryId = table.Column<int>(type: "int", nullable: true, comment: "取消の仕訳"),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierInvoices", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupplierInvoices_JournalEntries_CancelJournalEntryId",
                        column: x => x.CancelJournalEntryId,
                        principalTable: "JournalEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupplierInvoices_JournalEntries_JournalEntryId",
                        column: x => x.JournalEntryId,
                        principalTable: "JournalEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupplierInvoices_Suppliers_SupplierId",
                        column: x => x.SupplierId,
                        principalTable: "Suppliers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                },
                comment: "仕入先の請求書（入荷と突き合わせて仕入を確定する。買掛金は請求額）");

            migrationBuilder.CreateTable(
                name: "SupplierInvoiceLines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SupplierInvoiceId = table.Column<int>(type: "int", nullable: false),
                    LineNo = table.Column<int>(type: "int", nullable: false, comment: "行番号"),
                    ReceivingLineId = table.Column<int>(type: "int", nullable: true, comment: "結びつけた入荷の明細（結びつかない行は空）"),
                    ProductId = table.Column<int>(type: "int", nullable: true, comment: "商品（入荷に結びつく行だけ）"),
                    AccountId = table.Column<int>(type: "int", nullable: true, comment: "勘定科目（入荷に結びつかない行だけ）"),
                    Description = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, comment: "品名（入荷に結びつく行）または摘要"),
                    Unit = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true, comment: "入荷した単位（入荷に結びつく行）"),
                    ConversionQuantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false, defaultValue: 1m, comment: "換算数量（1つが基準単位いくつか）"),
                    Quantity = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false, comment: "請求数量（入荷した単位。結びつかない行は0）"),
                    UnitPrice = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false, comment: "請求書の単価（税抜。入荷した単位あたり）"),
                    TaxCategory = table.Column<int>(type: "int", nullable: false, comment: "税区分（1=標準、2=軽減、4=不課税、9=非課税）"),
                    Amount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "請求書の金額（円。税抜。値引きなどはマイナス）"),
                    ProvisionalAmount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "入荷の暫定の金額（円。税抜。結びつく行だけ）")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierInvoiceLines", x => x.Id);
                    table.CheckConstraint("CK_SupplierInvoiceLines_Kind", "([ReceivingLineId] IS NOT NULL AND [AccountId] IS NULL) OR ([ReceivingLineId] IS NULL AND [AccountId] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_SupplierInvoiceLines_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupplierInvoiceLines_Products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupplierInvoiceLines_ReceivingLines_ReceivingLineId",
                        column: x => x.ReceivingLineId,
                        principalTable: "ReceivingLines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupplierInvoiceLines_SupplierInvoices_SupplierInvoiceId",
                        column: x => x.SupplierInvoiceId,
                        principalTable: "SupplierInvoices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                },
                comment: "仕入先の請求書の明細（入荷の明細に結びつく行と、勘定科目で入れる行）");

            migrationBuilder.CreateTable(
                name: "SupplierInvoiceTaxes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SupplierInvoiceId = table.Column<int>(type: "int", nullable: false),
                    TaxCategory = table.Column<int>(type: "int", nullable: false, comment: "税区分"),
                    TaxRate = table.Column<decimal>(type: "decimal(5,4)", precision: 5, scale: 4, nullable: false, comment: "税率（0.10は10%）"),
                    AmountExcludingTax = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "この税率の税抜金額"),
                    TaxAmount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "この税率の消費税額（請求書に書かれた額。なければ自社の計算）"),
                    CalculatedTaxAmount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "自社の計算による消費税額"),
                    IsEntered = table.Column<bool>(type: "bit", nullable: false, comment: "請求書に書かれた額を入力したか")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierInvoiceTaxes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupplierInvoiceTaxes_SupplierInvoices_SupplierInvoiceId",
                        column: x => x.SupplierInvoiceId,
                        principalTable: "SupplierInvoices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                },
                comment: "仕入先の請求書の税率ごとの金額と消費税（確定した時点の値）");

            migrationBuilder.CreateIndex(
                name: "IX_Receivings_SupplierInvoiceId",
                table: "Receivings",
                column: "SupplierInvoiceId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierInvoiceLines_AccountId",
                table: "SupplierInvoiceLines",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierInvoiceLines_ProductId",
                table: "SupplierInvoiceLines",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierInvoiceLines_ReceivingLineId",
                table: "SupplierInvoiceLines",
                column: "ReceivingLineId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierInvoiceLines_SupplierInvoiceId_LineNo",
                table: "SupplierInvoiceLines",
                columns: new[] { "SupplierInvoiceId", "LineNo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupplierInvoices_CancelJournalEntryId",
                table: "SupplierInvoices",
                column: "CancelJournalEntryId",
                unique: true,
                filter: "[CancelJournalEntryId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierInvoices_InvoiceNumber",
                table: "SupplierInvoices",
                column: "InvoiceNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupplierInvoices_JournalEntryId",
                table: "SupplierInvoices",
                column: "JournalEntryId",
                unique: true,
                filter: "[JournalEntryId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierInvoices_SupplierId_InvoiceDate",
                table: "SupplierInvoices",
                columns: new[] { "SupplierId", "InvoiceDate" });

            migrationBuilder.CreateIndex(
                name: "IX_SupplierInvoices_SupplierId_SupplierInvoiceNumber",
                table: "SupplierInvoices",
                columns: new[] { "SupplierId", "SupplierInvoiceNumber" },
                unique: true,
                filter: "[Status] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierInvoiceTaxes_SupplierInvoiceId_TaxCategory",
                table: "SupplierInvoiceTaxes",
                columns: new[] { "SupplierInvoiceId", "TaxCategory" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Receivings_SupplierInvoices_SupplierInvoiceId",
                table: "Receivings",
                column: "SupplierInvoiceId",
                principalTable: "SupplierInvoices",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Receivings_SupplierInvoices_SupplierInvoiceId",
                table: "Receivings");

            migrationBuilder.DropTable(
                name: "SupplierInvoiceLines");

            migrationBuilder.DropTable(
                name: "SupplierInvoiceTaxes");

            migrationBuilder.DropTable(
                name: "SupplierInvoices");

            migrationBuilder.DropIndex(
                name: "IX_Receivings_SupplierInvoiceId",
                table: "Receivings");

            migrationBuilder.DropColumn(
                name: "SupplierInvoiceId",
                table: "Receivings");

            migrationBuilder.DropSequence(
                name: "SupplierInvoiceNumbers");
        }
    }
}
