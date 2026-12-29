using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Infrastructure.Persistence;

/// <summary>
/// SQL Server の SEQUENCE を使った伝票番号の採番（例：SO00000001）。番号は、接頭辞2文字＋数字8桁の固定桁（10文字）。
/// 桁を固定するのは、文字列として並べたときに番号の順になるようにするため（桁が増えると「SL1000000」が「SL999999」より前に並んでしまう）。
/// 数字が8桁に収まる上限（99,999,999）を超える番号は発行せず、エラーにする（DB の列は10文字。<see cref="DocumentNumbers.Format"/>）。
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

    /// <summary>開始在庫番号の SEQUENCE 名。</summary>
    public const string InventoryOpeningSequence = "InventoryOpeningNumbers";

    /// <summary>発注番号の SEQUENCE 名。</summary>
    public const string PurchaseOrderSequence = "PurchaseOrderNumbers";

    /// <summary>入荷番号の SEQUENCE 名。</summary>
    public const string ReceivingSequence = "ReceivingNumbers";

    /// <summary>仕入先の請求書（仕入）の社内番号の SEQUENCE 名。</summary>
    public const string SupplierInvoiceSequence = "SupplierInvoiceNumbers";

    /// <summary>仕入返品番号の SEQUENCE 名。</summary>
    public const string PurchaseReturnSequence = "PurchaseReturnNumbers";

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
            DocumentType.InventoryOpening => ($"SELECT NEXT VALUE FOR dbo.{InventoryOpeningSequence} AS [Value]", "IO"),
            DocumentType.PurchaseOrder => ($"SELECT NEXT VALUE FOR dbo.{PurchaseOrderSequence} AS [Value]", "PO"),
            DocumentType.Receiving => ($"SELECT NEXT VALUE FOR dbo.{ReceivingSequence} AS [Value]", "RV"),
            DocumentType.SupplierInvoice => ($"SELECT NEXT VALUE FOR dbo.{SupplierInvoiceSequence} AS [Value]", "PI"),
            DocumentType.PurchaseReturn => ($"SELECT NEXT VALUE FOR dbo.{PurchaseReturnSequence} AS [Value]", "RT"),
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
        };

        // NEXT VALUE FOR はサブクエリにできないため、結果を一覧で受けてから取り出す。
        var values = await db.Database.SqlQueryRaw<long>(sql).ToListAsync(cancellationToken);
        return DocumentNumbers.Format(prefix, values[0]);
    }
}
