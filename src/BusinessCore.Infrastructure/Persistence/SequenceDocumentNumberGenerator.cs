using BusinessCore.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Infrastructure.Persistence;

/// <summary>SQL Server の SEQUENCE を使った伝票番号の採番（例：SO000001）。</summary>
public sealed class SequenceDocumentNumberGenerator(BusinessCoreDbContext db) : IDocumentNumberGenerator
{
    /// <summary>受注番号の SEQUENCE 名。</summary>
    public const string SalesOrderSequence = "SalesOrderNumbers";

    /// <summary>出荷・売上伝票番号の SEQUENCE 名。</summary>
    public const string SalesSlipSequence = "SalesSlipNumbers";

    /// <summary>仕訳番号の SEQUENCE 名。</summary>
    public const string JournalSequence = "JournalNumbers";

    /// <summary>請求書番号の SEQUENCE 名。</summary>
    public const string InvoiceSequence = "InvoiceNumbers";

    /// <summary>入金番号の SEQUENCE 名。</summary>
    public const string ReceiptSequence = "ReceiptNumbers";

    /// <inheritdoc/>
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
