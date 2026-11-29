using BusinessCore.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Infrastructure.Persistence;

/// <summary>SQL Server の SEQUENCE を使った伝票番号の採番（例：SO000001）。</summary>
public sealed class SequenceDocumentNumberGenerator(BusinessCoreDbContext db) : IDocumentNumberGenerator
{
    public const string SalesOrderSequence = "SalesOrderNumbers";

    public async Task<string> NextAsync(DocumentType type, CancellationToken cancellationToken = default)
    {
        var (sql, prefix) = type switch
        {
            DocumentType.SalesOrder => ($"SELECT NEXT VALUE FOR dbo.{SalesOrderSequence} AS [Value]", "SO"),
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
        };

        // NEXT VALUE FOR はサブクエリにできないため、結果を一覧で受けてから取り出す。
        var values = await db.Database.SqlQueryRaw<long>(sql).ToListAsync(cancellationToken);
        return $"{prefix}{values[0]:D6}";
    }
}
