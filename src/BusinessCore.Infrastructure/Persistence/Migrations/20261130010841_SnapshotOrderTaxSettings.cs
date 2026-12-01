using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SnapshotOrderTaxSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AmountRounding",
                table: "SalesOrders",
                type: "int",
                nullable: false,
                defaultValue: 1,
                comment: "受注時点の金額の端数処理（1=切捨、2=四捨五入、3=切上）");

            migrationBuilder.AddColumn<int>(
                name: "TaxRounding",
                table: "SalesOrders",
                type: "int",
                nullable: false,
                defaultValue: 1,
                comment: "受注時点の消費税の端数処理（1=切捨、2=四捨五入、3=切上）");

            migrationBuilder.AddColumn<int>(
                name: "TaxUnit",
                table: "SalesOrders",
                type: "int",
                nullable: false,
                defaultValue: 1,
                comment: "受注時点の消費税の計算単位（1=請求、2=伝票、3=明細）");

            // Existing orders keep the amounts shown until now: copy the settings resolved from the current masters.
            migrationBuilder.Sql(
                """
                EXEC(N'
                UPDATE o SET
                    TaxUnit = COALESCE(b.TaxCalculationUnit, cp.TaxCalculationUnit, 1),
                    TaxRounding = COALESCE(b.TaxRounding, cp.TaxRounding, 1),
                    AmountRounding = COALESCE(b.AmountRounding, cp.AmountRounding, 1)
                FROM SalesOrders AS o
                INNER JOIN Customers AS c ON c.Id = o.CustomerId
                INNER JOIN Customers AS b ON b.Id = COALESCE(c.BillingCustomerId, c.Id)
                OUTER APPLY (SELECT TOP (1) * FROM CompanyProfiles ORDER BY Id) AS cp;
                ');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AmountRounding",
                table: "SalesOrders");

            migrationBuilder.DropColumn(
                name: "TaxRounding",
                table: "SalesOrders");

            migrationBuilder.DropColumn(
                name: "TaxUnit",
                table: "SalesOrders");
        }
    }
}
