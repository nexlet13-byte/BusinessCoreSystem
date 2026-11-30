using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddShipmentsAndJournals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence(
                name: "JournalNumbers");

            migrationBuilder.CreateSequence(
                name: "SalesSlipNumbers");

            migrationBuilder.CreateTable(
                name: "JournalEntries",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    EntryNumber = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false, comment: "仕訳番号"),
                    EntryDate = table.Column<DateOnly>(type: "date", nullable: false, comment: "仕訳の日付"),
                    Description = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, comment: "摘要"),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JournalEntries", x => x.Id);
                },
                comment: "仕訳");

            migrationBuilder.CreateTable(
                name: "JournalLines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    JournalEntryId = table.Column<int>(type: "int", nullable: false),
                    LineNo = table.Column<int>(type: "int", nullable: false),
                    AccountId = table.Column<int>(type: "int", nullable: false),
                    Debit = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "借方金額（赤仕訳はマイナス）"),
                    Credit = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "貸方金額（赤仕訳はマイナス）"),
                    CustomerId = table.Column<int>(type: "int", nullable: true, comment: "補助（得意先）")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JournalLines", x => x.Id);
                    table.CheckConstraint("CK_JournalLines_OneSide", "[Debit] = 0 OR [Credit] = 0");
                    table.ForeignKey(
                        name: "FK_JournalLines_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_JournalLines_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_JournalLines_JournalEntries_JournalEntryId",
                        column: x => x.JournalEntryId,
                        principalTable: "JournalEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                },
                comment: "仕訳明細");

            migrationBuilder.CreateTable(
                name: "SalesSlips",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SlipNumber = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false, comment: "伝票番号"),
                    SalesOrderId = table.Column<int>(type: "int", nullable: false),
                    CustomerId = table.Column<int>(type: "int", nullable: false, comment: "得意先"),
                    BillingCustomerId = table.Column<int>(type: "int", nullable: false, comment: "請求先（出荷時点）"),
                    ShipmentDate = table.Column<DateOnly>(type: "date", nullable: false, comment: "出荷日（赤伝は赤伝の日付）"),
                    SalesDate = table.Column<DateOnly>(type: "date", nullable: true, comment: "売上計上日（null=未計上）"),
                    RecognitionBasis = table.Column<int>(type: "int", nullable: false, comment: "計上基準（1=出荷基準、2=検収基準）"),
                    Status = table.Column<int>(type: "int", nullable: false, comment: "状態（1=未検収、2=売上計上、3=赤伝取消、9=出荷取消）"),
                    ReversalOfId = table.Column<int>(type: "int", nullable: true, comment: "赤伝の場合の元の伝票"),
                    TaxUnit = table.Column<int>(type: "int", nullable: false, comment: "消費税の計算単位（受注時点）"),
                    TaxRounding = table.Column<int>(type: "int", nullable: false, comment: "消費税の端数処理（受注時点）"),
                    AmountRounding = table.Column<int>(type: "int", nullable: false, comment: "金額の端数処理（受注時点）"),
                    StaffEmployeeId = table.Column<int>(type: "int", nullable: true),
                    DepartmentId = table.Column<int>(type: "int", nullable: true),
                    DeliveryName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    DeliveryPostalCode = table.Column<string>(type: "nvarchar(8)", maxLength: 8, nullable: true),
                    DeliveryAddress = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    DeliveryPhone = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    Note = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    AmountExcludingTax = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "税抜金額（円）"),
                    TaxAmount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "消費税（円）"),
                    JournalEntryId = table.Column<int>(type: "int", nullable: true, comment: "売上の仕訳"),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SalesSlips", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SalesSlips_Customers_BillingCustomerId",
                        column: x => x.BillingCustomerId,
                        principalTable: "Customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SalesSlips_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SalesSlips_Departments_DepartmentId",
                        column: x => x.DepartmentId,
                        principalTable: "Departments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SalesSlips_Employees_StaffEmployeeId",
                        column: x => x.StaffEmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SalesSlips_JournalEntries_JournalEntryId",
                        column: x => x.JournalEntryId,
                        principalTable: "JournalEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SalesSlips_SalesOrders_SalesOrderId",
                        column: x => x.SalesOrderId,
                        principalTable: "SalesOrders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SalesSlips_SalesSlips_ReversalOfId",
                        column: x => x.ReversalOfId,
                        principalTable: "SalesSlips",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                },
                comment: "出荷・売上伝票");

            migrationBuilder.CreateTable(
                name: "SalesSlipLines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SalesSlipId = table.Column<int>(type: "int", nullable: false),
                    LineNo = table.Column<int>(type: "int", nullable: false),
                    OrderLineNo = table.Column<int>(type: "int", nullable: false, comment: "出荷元の受注の行番号"),
                    ProductId = table.Column<int>(type: "int", nullable: false),
                    ProductName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Unit = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false, comment: "数量（赤伝はマイナス）"),
                    UnitPrice = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    TaxCategory = table.Column<int>(type: "int", nullable: false, comment: "税区分（1=標準、2=軽減、9=非課税）"),
                    Amount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false, comment: "税抜金額（円）")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SalesSlipLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SalesSlipLines_Products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SalesSlipLines_SalesSlips_SalesSlipId",
                        column: x => x.SalesSlipId,
                        principalTable: "SalesSlips",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                },
                comment: "出荷・売上明細");

            migrationBuilder.CreateTable(
                name: "SalesSlipTaxes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SalesSlipId = table.Column<int>(type: "int", nullable: false),
                    TaxCategory = table.Column<int>(type: "int", nullable: false),
                    TaxRate = table.Column<decimal>(type: "decimal(5,4)", precision: 5, scale: 4, nullable: false, comment: "税率（0.1=10%）"),
                    AmountExcludingTax = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                    TaxAmount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                    IsAdjusted = table.Column<bool>(type: "bit", nullable: false, comment: "消費税を手入力した")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SalesSlipTaxes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SalesSlipTaxes_SalesSlips_SalesSlipId",
                        column: x => x.SalesSlipId,
                        principalTable: "SalesSlips",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                },
                comment: "出荷・売上の税率ごとの消費税");

            migrationBuilder.CreateIndex(
                name: "IX_JournalEntries_EntryDate",
                table: "JournalEntries",
                column: "EntryDate");

            migrationBuilder.CreateIndex(
                name: "IX_JournalEntries_EntryNumber",
                table: "JournalEntries",
                column: "EntryNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_JournalLines_AccountId",
                table: "JournalLines",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_JournalLines_CustomerId",
                table: "JournalLines",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_JournalLines_JournalEntryId_LineNo",
                table: "JournalLines",
                columns: new[] { "JournalEntryId", "LineNo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SalesSlipLines_ProductId",
                table: "SalesSlipLines",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_SalesSlipLines_SalesSlipId_LineNo",
                table: "SalesSlipLines",
                columns: new[] { "SalesSlipId", "LineNo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SalesSlips_BillingCustomerId",
                table: "SalesSlips",
                column: "BillingCustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_SalesSlips_CustomerId",
                table: "SalesSlips",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_SalesSlips_DepartmentId",
                table: "SalesSlips",
                column: "DepartmentId");

            migrationBuilder.CreateIndex(
                name: "IX_SalesSlips_JournalEntryId",
                table: "SalesSlips",
                column: "JournalEntryId",
                unique: true,
                filter: "[JournalEntryId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_SalesSlips_ReversalOfId",
                table: "SalesSlips",
                column: "ReversalOfId",
                unique: true,
                filter: "[ReversalOfId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_SalesSlips_SalesDate",
                table: "SalesSlips",
                column: "SalesDate");

            migrationBuilder.CreateIndex(
                name: "IX_SalesSlips_SalesOrderId",
                table: "SalesSlips",
                column: "SalesOrderId");

            migrationBuilder.CreateIndex(
                name: "IX_SalesSlips_ShipmentDate",
                table: "SalesSlips",
                column: "ShipmentDate");

            migrationBuilder.CreateIndex(
                name: "IX_SalesSlips_SlipNumber",
                table: "SalesSlips",
                column: "SlipNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SalesSlips_StaffEmployeeId",
                table: "SalesSlips",
                column: "StaffEmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_SalesSlipTaxes_SalesSlipId_TaxCategory",
                table: "SalesSlipTaxes",
                columns: new[] { "SalesSlipId", "TaxCategory" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "JournalLines");

            migrationBuilder.DropTable(
                name: "SalesSlipLines");

            migrationBuilder.DropTable(
                name: "SalesSlipTaxes");

            migrationBuilder.DropTable(
                name: "SalesSlips");

            migrationBuilder.DropTable(
                name: "JournalEntries");

            migrationBuilder.DropSequence(
                name: "JournalNumbers");

            migrationBuilder.DropSequence(
                name: "SalesSlipNumbers");
        }
    }
}
