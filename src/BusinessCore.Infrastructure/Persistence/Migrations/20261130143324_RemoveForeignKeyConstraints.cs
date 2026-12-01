using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RemoveForeignKeyConstraints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 業務テーブルには外部キー制約を持たせない（NoForeignKeyMigrationsSqlGenerator を参照）。
            // 以前のマイグレーションで作られた制約を削除する。ASP.NET Identity のテーブルは残す。
            migrationBuilder.Sql(
                """
                DECLARE @sql nvarchar(max) = N'';
                SELECT @sql += N'ALTER TABLE ' + QUOTENAME(SCHEMA_NAME(t.schema_id)) + N'.' + QUOTENAME(t.name)
                    + N' DROP CONSTRAINT ' + QUOTENAME(f.name) + N';'
                FROM sys.foreign_keys AS f
                INNER JOIN sys.tables AS t ON t.object_id = f.parent_object_id
                WHERE t.name NOT LIKE N'AspNet%';
                EXEC sp_executesql @sql;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 制約は元に戻さない。
        }
    }
}
