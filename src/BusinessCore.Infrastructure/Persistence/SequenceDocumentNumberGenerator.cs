using BusinessCore.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Infrastructure.Persistence;

/// <summary>SQL Server の SEQUENCE を使った伝票番号の採番（例：SO000001）。</summary>
public sealed class SequenceDocumentNumberGenerator(BusinessCoreDbContext db) : IDocumentNumberGenerator
{
    public const string SalesOrderSequence = "SalesOrderNumbers";

    public const string SalesSlipSequence = "SalesSlipNumbers";

    public const string JournalSequence = "JournalNumbers";

    public const string InvoiceSequence = "InvoiceNumbers";

    public const string ReceiptSequence = "ReceiptNumbers";

    public async Task<string> NextAsync(DocumentType type, CancellationToken cancellationToken = default)
    {
        var (sql, prefix) = type switch
        {
            DocumentType.SalesOrder => ($"SELECT NEXT VALUE FOR dbo.{SalesOrderSequence} AS [Value]", "SO"),
            DocumentType.SalesSlip => ($"SELECT NEXT VALUE FOR dbo.{SalesSlipSequence} AS [Value]", "SL"),
            DocumentType.Journal => ($"SELECT NEXT VALUE FOR dbo.{JournalSequence} AS [Value]", "JE"),
            DocumentType.Invoice => ($"SELECT NEXT VALUE FOR dbo.{InvoiceSequence} AS [Value]", "IV"),
            DocumentType.Receipt => ($"SELECT NEXT VALUE FOR dbo.{ReceiptSequence} AS [Value]", "RC"),
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
        };

        // NEXT VALUE FOR はサブクエリにできないため、結果を一覧で受けてから取り出す。
        var values = await db.Database.SqlQueryRaw<long>(sql).ToListAsync(cancellationToken);
        return $"{prefix}{values[0]:D6}";
    }
}
