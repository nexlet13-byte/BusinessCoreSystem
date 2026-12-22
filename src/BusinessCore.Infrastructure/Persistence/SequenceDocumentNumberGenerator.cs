using System.Globalization;
using BusinessCore.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Infrastructure.Persistence;

/// <summary>
/// SQL Server の SEQUENCE を使った伝票番号の採番（例：SO00000001）。番号は、接頭辞2文字＋数字8桁の固定桁（10文字）。
/// 桁を固定するのは、文字列として並べたときに番号の順になるようにするため（桁が増えると「SL1000000」が「SL999999」より前に並んでしまう）。
/// 数字が8桁に収まる上限（99,999,999）を超える番号は発行せず、エラーにする（DB の列は10文字）。
/// </summary>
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

    /// <summary>番号の数字の桁数（0で埋めて固定する）。接頭辞2文字と合わせて、DB の列の長さ（10文字）に収まる。</summary>
    public const int Digits = 8;

    /// <summary>発行できる番号の数字の上限（8桁で表せる最大の数）。</summary>
    public const long MaxNumber = 99_999_999;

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
        var number = values[0];
        if (number > MaxNumber)
        {
            throw new InvalidOperationException($"{prefix} の番号が上限（{MaxNumber:N0}）に達しました。番号の桁数を見直してください。");
        }

        return $"{prefix}{number.ToString($"D{Digits}", CultureInfo.InvariantCulture)}";
    }
}
