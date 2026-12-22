namespace BusinessCore.Infrastructure.Persistence;

/// <summary>
/// 伝票番号の桁数をそろえる移行（<c>FixedWidthDocumentNumbers</c>）の SQL。移行と、移行の確認のテストの両方から使う。
/// 番号の列は形式が決まっているので、関数を使わずに一括で書き換える。
/// 番号を文章の中に書き込んだ列（取消の備考・仕訳の摘要など）は、文章の中から番号を探して直す関数を使う。
/// </summary>
public static class DocumentNumberMigration
{
    /// <summary>文章の中の番号を直す関数の名前（移行の間だけ作る）。</summary>
    public const string FunctionName = "dbo.__ReformatDocumentNumbers";

    /// <summary>番号を持つ列（テーブル、列）。番号そのものの列。</summary>
    public static readonly IReadOnlyList<(string Table, string Column)> NumberColumns =
    [
        ("SalesOrders", "OrderNumber"),
        ("SalesSlips", "SlipNumber"),
        ("SalesSlipLines", "RelatedSlipNumber"),
        ("JournalEntries", "EntryNumber"),
        ("Invoices", "InvoiceNumber"),
        ("Receipts", "ReceiptNumber"),
        ("SubmissionRecords", "DocumentNumber"),
    ];

    /// <summary>番号を文章の中に書き込んだ列（テーブル、列、列の長さ）。アプリが書く文章（取消・赤伝・現金売りの備考、仕訳の摘要）の列だけ。</summary>
    public static readonly IReadOnlyList<(string Table, string Column, int MaxLength)> TextColumns =
    [
        ("SalesSlips", "Note", 200),
        ("Receipts", "Note", 200),
        ("JournalEntries", "Description", 200),
    ];

    /// <summary>
    /// 文章の中の番号（接頭辞＋数字）を直す関数を作る SQL。第2引数が 8 なら、6〜7桁の番号を8桁にする。6 なら、8桁で0から始まる番号を6桁（7桁以上の値はそのまま）に戻す。
    /// 直すのは、接頭辞の直前が英数字でない番号だけ（「XSL1234567」のような語の途中は直さない）。大文字小文字は区別する。
    /// </summary>
    public const string CreateFunctionSql = @"
CREATE FUNCTION dbo.__ReformatDocumentNumbers(@text nvarchar(max), @toWidth int)
RETURNS nvarchar(max)
AS
BEGIN
    IF @text IS NULL RETURN NULL;
    DECLARE @i int = 1, @prefix nchar(2), @out nvarchar(max), @rest nvarchar(max), @p int, @digits int,
            @run nvarchar(4000), @prev nvarchar(1), @value bigint;
    WHILE @i <= 5
    BEGIN
        SET @prefix = CHOOSE(@i, N'SO', N'SL', N'JE', N'IV', N'RC');
        SET @out = N'';
        SET @rest = @text;
        WHILE 1 = 1
        BEGIN
            SET @p = PATINDEX(N'%' + @prefix + N'[0-9]%' COLLATE Latin1_General_BIN2, @rest COLLATE Latin1_General_BIN2);
            IF @p = 0
            BEGIN
                SET @out = @out + @rest;
                BREAK;
            END;
            SET @prev = RIGHT(@out + LEFT(@rest, @p - 1), 1);
            SET @out = @out + LEFT(@rest, @p + 1);
            SET @rest = SUBSTRING(@rest, @p + 2, DATALENGTH(@rest) / 2);
            SET @digits = PATINDEX(N'%[^0-9]%' COLLATE Latin1_General_BIN2, @rest COLLATE Latin1_General_BIN2 + N'x') - 1;
            SET @run = LEFT(@rest, @digits);
            SET @rest = SUBSTRING(@rest, @digits + 1, DATALENGTH(@rest) / 2);
            IF NOT (@prev LIKE N'[A-Za-z0-9]' COLLATE Latin1_General_BIN2)
            BEGIN
                IF @toWidth = 8 AND LEN(@run) IN (6, 7)
                    SET @run = REPLICATE(N'0', 8 - LEN(@run)) + @run;
                ELSE IF @toWidth = 6 AND LEN(@run) = 8 AND LEFT(@run, 1) = N'0'
                BEGIN
                    SET @value = CAST(@run AS bigint);
                    SET @run = CAST(@value AS nvarchar(20));
                    IF LEN(@run) < 6 SET @run = REPLICATE(N'0', 6 - LEN(@run)) + @run;
                END;
            END;
            SET @out = @out + @run;
        END;
        SET @text = @out;
        SET @i += 1;
    END;
    RETURN @text;
END";

    /// <summary>関数を消す SQL。</summary>
    public const string DropFunctionSql = "DROP FUNCTION dbo.__ReformatDocumentNumbers";

    /// <summary>番号の列を、6〜7桁から8桁にする SQL（番号の形をした値だけ。ほかは触らない）。</summary>
    /// <param name="table">テーブル名。</param>
    /// <param name="column">列名。</param>
    /// <returns>更新の SQL。</returns>
    public static string NumberUpSql(string table, string column) => $@"
UPDATE [{table}] SET [{column}] = LEFT([{column}], 2) + REPLICATE(N'0', 10 - LEN([{column}])) + SUBSTRING([{column}], 3, 20)
WHERE LEFT([{column}], 2) IN (N'SO', N'SL', N'JE', N'IV', N'RC') AND LEN([{column}]) IN (8, 9)
  AND SUBSTRING([{column}], 3, 20) NOT LIKE N'%[^0-9]%'";

    /// <summary>番号の列を、8桁から6桁に戻す SQL（0から始まる8桁だけ。100万以上の番号は7〜8桁のまま残る）。</summary>
    /// <param name="table">テーブル名。</param>
    /// <param name="column">列名。</param>
    /// <returns>更新の SQL。</returns>
    public static string NumberDownSql(string table, string column) => $@"
UPDATE [{table}] SET [{column}] = LEFT([{column}], 2)
  + RIGHT(N'000000' + CAST(TRY_CAST(SUBSTRING([{column}], 3, 8) AS bigint) AS nvarchar(20)),
          CASE WHEN TRY_CAST(SUBSTRING([{column}], 3, 8) AS bigint) > 999999 THEN LEN(CAST(TRY_CAST(SUBSTRING([{column}], 3, 8) AS bigint) AS nvarchar(20))) ELSE 6 END)
WHERE LEFT([{column}], 2) IN (N'SO', N'SL', N'JE', N'IV', N'RC') AND LEN([{column}]) = 10
  AND SUBSTRING([{column}], 3, 8) NOT LIKE N'%[^0-9]%' AND SUBSTRING([{column}], 3, 1) = N'0'";

    /// <summary>
    /// 文章の列の番号を直す SQL。直した結果が列の長さを超える行は、直さずに残す（長い備考に番号を書いた場合）。
    /// 直せなかった行の数は、メッセージとして出す。
    /// </summary>
    /// <param name="table">テーブル名。</param>
    /// <param name="column">列名。</param>
    /// <param name="maxLength">列の長さ。</param>
    /// <param name="toWidth">8 なら6〜7桁を8桁に、6 なら8桁を6桁に戻す。</param>
    /// <returns>更新の SQL。</returns>
    public static string TextSql(string table, string column, int maxLength, int toWidth) => $@"
UPDATE t SET t.[{column}] = n.[Value]
FROM [{table}] AS t CROSS APPLY (SELECT {FunctionName}(t.[{column}], {toWidth}) AS [Value]) AS n
WHERE t.[{column}] LIKE N'%[SJIR][OLEVC][0-9]%' AND n.[Value] <> t.[{column}] AND LEN(n.[Value]) <= {maxLength};
DECLARE @skipped int = (SELECT COUNT(*) FROM [{table}] AS t CROSS APPLY (SELECT {FunctionName}(t.[{column}], {toWidth}) AS [Value]) AS n
                        WHERE t.[{column}] LIKE N'%[SJIR][OLEVC][0-9]%' AND n.[Value] <> t.[{column}] AND LEN(n.[Value]) > {maxLength});
IF @skipped > 0 PRINT N'{table}.{column}: 番号を直すと列の長さを超える行は、直さずに残しました。' + CAST(@skipped AS nvarchar(20)) + N' 行'";
}
