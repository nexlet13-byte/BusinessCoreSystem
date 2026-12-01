using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSlipCorrectionAndAdjustment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "AdjustmentAmount",
                table: "SalesSlipTaxes",
                type: "decimal(18,0)",
                precision: 18,
                scale: 0,
                nullable: false,
                defaultValue: 0m,
                comment: "消費税のうち、消費税調整の行の額");

            migrationBuilder.AddColumn<int>(
                name: "CorrectionOfId",
                table: "SalesSlips",
                type: "int",
                nullable: true,
                comment: "訂正後の伝票の場合の元の伝票");

            migrationBuilder.AlterColumn<int>(
                name: "Behavior",
                table: "SalesSlipLines",
                type: "int",
                nullable: false,
                defaultValue: 1,
                comment: "区分の扱い（1=通常、2=値引き、3=サンプル、4=送料・手数料、5=諸口、6=返品、7=割戻し、8=金額調整、9=消費税調整）",
                oldClrType: typeof(int),
                oldType: "int",
                oldDefaultValue: 1,
                oldComment: "区分の扱い（1=通常、2=値引き、3=サンプル、4=送料・手数料、5=諸口）");

            migrationBuilder.AddColumn<string>(
                name: "RelatedSlipNumber",
                table: "SalesSlipLines",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: true,
                comment: "調整する元の伝票番号");

            migrationBuilder.AddColumn<decimal>(
                name: "TaxDelta",
                table: "SalesSlipLines",
                type: "decimal(18,0)",
                precision: 18,
                scale: 0,
                nullable: false,
                defaultValue: 0m,
                comment: "消費税調整の行で加減する消費税（円）");

            migrationBuilder.CreateIndex(
                name: "IX_SalesSlips_CorrectionOfId",
                table: "SalesSlips",
                column: "CorrectionOfId");

            migrationBuilder.AddForeignKey(
                name: "FK_SalesSlips_SalesSlips_CorrectionOfId",
                table: "SalesSlips",
                column: "CorrectionOfId",
                principalTable: "SalesSlips",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_SalesSlips_SalesSlips_CorrectionOfId",
                table: "SalesSlips");

            migrationBuilder.DropIndex(
                name: "IX_SalesSlips_CorrectionOfId",
                table: "SalesSlips");

            migrationBuilder.DropColumn(
                name: "AdjustmentAmount",
                table: "SalesSlipTaxes");

            migrationBuilder.DropColumn(
                name: "CorrectionOfId",
                table: "SalesSlips");

            migrationBuilder.DropColumn(
                name: "RelatedSlipNumber",
                table: "SalesSlipLines");

            migrationBuilder.DropColumn(
                name: "TaxDelta",
                table: "SalesSlipLines");

            migrationBuilder.AlterColumn<int>(
                name: "Behavior",
                table: "SalesSlipLines",
                type: "int",
                nullable: false,
                defaultValue: 1,
                comment: "区分の扱い（1=通常、2=値引き、3=サンプル、4=送料・手数料、5=諸口）",
                oldClrType: typeof(int),
                oldType: "int",
                oldDefaultValue: 1,
                oldComment: "区分の扱い（1=通常、2=値引き、3=サンプル、4=送料・手数料、5=諸口、6=返品、7=割戻し、8=金額調整、9=消費税調整）");
        }
    }
}
