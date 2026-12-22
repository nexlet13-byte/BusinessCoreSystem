using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// 伝票番号（受注 SO・売上 SL・仕訳 JE・請求 IV・入金 RC）の数字を、8桁の固定桁にそろえる。
    /// 番号の列と、番号を文章の中に書き込んだ列（取消の備考・仕訳の摘要）を、0を足して直す。
    /// 列の長さは変えない（接頭辞2文字＋8桁＝10文字で、今の列に収まる）。
    /// </summary>
    public partial class FixedWidthDocumentNumbers : Migration
    {
        /// <summary>番号の数字の桁数を指定の桁にそろえる関数（移行の間だけ作る）。0を足して桁をそろえ、0を取る向きにも使う。</summary>
        private const string CreateFunction = @"
CREATE FUNCTION dbo.__ReformatDocumentNumbers(@text nvarchar(max), @width int)
RETURNS nvarchar(max)
AS
BEGIN
    IF @text IS NULL RETURN NULL;
    DECLARE @i int = 1, @prefix nchar(2), @out nvarchar(max), @rest nvarchar(max), @p int, @digits int, @run nvarchar(100);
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
            SET @out = @out + LEFT(@rest, @p + 1);
            SET @rest = SUBSTRING(@rest, @p + 2, DATALENGTH(@rest) / 2);
            SET @digits = PATINDEX(N'%[^0-9]%', @rest + N'x') - 1;
            SET @run = LEFT(@rest, @digits);
            SET @rest = SUBSTRING(@rest, @digits + 1, DATALENGTH(@rest) / 2);
            IF LEN(@run) < @width
            BEGIN
                -- 以前の番号は6桁以上。それより短い数字（文章の中の別の数字）は直さない。
                IF LEN(@run) >= 6
                    SET @run = REPLICATE(N'0', @width - LEN(@run)) + @run;
            END
            ELSE
                WHILE LEN(@run) > @width AND LEFT(@run, 1) = N'0'
                    SET @run = SUBSTRING(@run, 2, 100);
            SET @out = @out + @run;
        END;
        SET @text = @out;
        SET @i += 1;
    END;
    RETURN @text;
END";

        /// <summary>番号を持つ列（テーブル、列）。番号の列と、番号を文章の中に書き込んだ列。</summary>
        private static readonly (string Table, string Column)[] Columns =
        [
            ("SalesOrders", "OrderNumber"),
            ("SalesOrders", "Note"),
            ("SalesSlips", "SlipNumber"),
            ("SalesSlips", "Note"),
            ("SalesSlipLines", "RelatedSlipNumber"),
            ("JournalEntries", "EntryNumber"),
            ("JournalEntries", "Description"),
            ("Invoices", "InvoiceNumber"),
            ("Receipts", "ReceiptNumber"),
            ("Receipts", "Note"),
            ("SubmissionRecords", "DocumentNumber"),
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder) => Reformat(migrationBuilder, 8);

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) => Reformat(migrationBuilder, 6);

        /// <summary>番号の数字の桁数を、指定の桁にそろえる。</summary>
        /// <param name="migrationBuilder">移行の操作。</param>
        /// <param name="width">桁数。</param>
        private static void Reformat(MigrationBuilder migrationBuilder, int width)
        {
            migrationBuilder.Sql(CreateFunction);
            foreach (var (table, column) in Columns)
            {
                // 番号のある行だけを更新する（接頭辞の直後が数字の行）。
                migrationBuilder.Sql(
                    $@"UPDATE [{table}] SET [{column}] = dbo.__ReformatDocumentNumbers([{column}], {width})
WHERE [{column}] LIKE N'%[SJIR][OLEVC][0-9]%'");
            }

            migrationBuilder.Sql("DROP FUNCTION dbo.__ReformatDocumentNumbers");
        }
    }
}
