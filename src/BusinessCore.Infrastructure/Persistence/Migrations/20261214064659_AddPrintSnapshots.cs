using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPrintSnapshots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PrintSnapshot",
                table: "SalesSlips",
                type: "nvarchar(max)",
                nullable: true,
                comment: "出荷した時点の、納品書に印字するマスタの内容（JSON）");

            migrationBuilder.AddColumn<string>(
                name: "PrintSnapshot",
                table: "Invoices",
                type: "nvarchar(max)",
                nullable: true,
                comment: "締めた時点の、請求書に印字するマスタの内容（JSON）");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PrintSnapshot",
                table: "SalesSlips");

            migrationBuilder.DropColumn(
                name: "PrintSnapshot",
                table: "Invoices");
        }
    }
}
