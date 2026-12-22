using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// 伝票番号（受注 SO・売上 SL・仕訳 JE・請求 IV・入金 RC）の数字を、8桁の固定桁にそろえる。
    /// 番号の列と、アプリが番号を文章の中に書き込んだ列（取消・赤伝・現金売りの備考、仕訳の摘要）を直す。
    /// 列の長さは変えない（接頭辞2文字＋8桁＝10文字で、今の列に収まる）。SQL は <see cref="DocumentNumberMigration"/>。
    /// </summary>
    public partial class FixedWidthDocumentNumbers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder) => Reformat(migrationBuilder, 8);

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) => Reformat(migrationBuilder, 6);

        /// <summary>番号の数字の桁数を、指定の桁にそろえる。</summary>
        /// <param name="migrationBuilder">移行の操作。</param>
        /// <param name="width">桁数（8 か 6）。</param>
        private static void Reformat(MigrationBuilder migrationBuilder, int width)
        {
            foreach (var (table, column) in DocumentNumberMigration.NumberColumns)
            {
                migrationBuilder.Sql(width == 8 ? DocumentNumberMigration.NumberUpSql(table, column) : DocumentNumberMigration.NumberDownSql(table, column));
            }

            migrationBuilder.Sql(DocumentNumberMigration.CreateFunctionSql);
            foreach (var (table, column, maxLength) in DocumentNumberMigration.TextColumns)
            {
                migrationBuilder.Sql(DocumentNumberMigration.TextSql(table, column, maxLength, width));
            }

            migrationBuilder.Sql(DocumentNumberMigration.DropFunctionSql);
        }
    }
}
