using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Update;

namespace BusinessCore.Infrastructure.Persistence;

/// <summary>
/// 業務テーブルには、データベースの外部キー制約を作らない（データの手直しをしやすくするため）。
/// EF のモデルには関係を残すので、コードと ER 図はそのまま。ログイン用の AspNet* テーブルは対象外。
/// 参照切れは docs/sql/check-references.sql で確認する。
/// </summary>
public sealed class NoForeignKeyMigrationsSqlGenerator(
    MigrationsSqlGeneratorDependencies dependencies, ICommandBatchPreparer commandBatchPreparer)
    : SqlServerMigrationsSqlGenerator(dependencies, commandBatchPreparer)
{
    /// <summary>外部キー制約を残すテーブルかを判定する。</summary>
    /// <param name="table">テーブル名。</param>
    /// <returns>残すなら true。</returns>
    private static bool KeepsForeignKeys(string table) => table.StartsWith("AspNet", StringComparison.Ordinal);

    /// <inheritdoc/>
    protected override void Generate(
        CreateTableOperation operation, IModel? model, MigrationCommandListBuilder builder, bool terminate = true)
    {
        ArgumentNullException.ThrowIfNull(operation);
        if (!KeepsForeignKeys(operation.Name))
        {
            operation.ForeignKeys.Clear();
        }

        base.Generate(operation, model, builder, terminate);
    }

    /// <inheritdoc/>
    protected override void Generate(
        AddForeignKeyOperation operation, IModel? model, MigrationCommandListBuilder builder, bool terminate = true)
    {
        ArgumentNullException.ThrowIfNull(operation);
        if (KeepsForeignKeys(operation.Table))
        {
            base.Generate(operation, model, builder, terminate);
        }
    }

    /// <inheritdoc/>
    protected override void Generate(
        DropForeignKeyOperation operation, IModel? model, MigrationCommandListBuilder builder, bool terminate = true)
    {
        ArgumentNullException.ThrowIfNull(operation);
        if (KeepsForeignKeys(operation.Table))
        {
            base.Generate(operation, model, builder, terminate);
        }
    }
}
