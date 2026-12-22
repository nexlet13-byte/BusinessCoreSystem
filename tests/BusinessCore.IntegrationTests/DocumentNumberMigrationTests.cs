using BusinessCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.IntegrationTests;

/// <summary>伝票番号の桁をそろえる移行（<see cref="DocumentNumberMigration"/>）の SQL の確認。一時テーブルに値を入れて、直る値と直らない値を確かめる。</summary>
public class DocumentNumberMigrationTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    /// <summary>
    /// 一時テーブル（番号の列 Num と文章の列 Txt）に値を入れ、与えた SQL を実行して、直した後の値を順に返す。
    /// 文章を直す関数は、実行の間だけ作る。
    /// </summary>
    private Task<List<(string? Num, string? Txt)>> RunAsync(IReadOnlyList<(string? Num, string? Txt)> inputs, string numberSql, string textSql)
        => DbAsync(async db =>
        {
            var connection = db.Database.GetDbConnection();
            await connection.OpenAsync();
            try
            {
                async Task ExecuteAsync(string sql)
                {
                    await using var command = connection.CreateCommand();
                    command.CommandText = sql;
                    await command.ExecuteNonQueryAsync();
                }

                await ExecuteAsync($"IF OBJECT_ID(N'{DocumentNumberMigration.FunctionName}') IS NOT NULL {DocumentNumberMigration.DropFunctionSql}");
                await ExecuteAsync(DocumentNumberMigration.CreateFunctionSql);
                try
                {
                    string Literal(string? value) => value is null ? "NULL" : $"N'{value.Replace("'", "''", StringComparison.Ordinal)}'";
                    var values = string.Join(",", inputs.Select(i => $"({Literal(i.Num)},{Literal(i.Txt)})"));
                    await ExecuteAsync(
                        "CREATE TABLE #t (Id int IDENTITY PRIMARY KEY, Num nvarchar(10) NULL, Txt nvarchar(200) NULL);\n"
                        + $"INSERT #t (Num, Txt) VALUES {values};\n{numberSql};\n{textSql};");
                    await using var select = connection.CreateCommand();
                    select.CommandText = "SELECT Num, Txt FROM #t ORDER BY Id";
                    var rows = new List<(string? Num, string? Txt)>();
                    await using var reader = await select.ExecuteReaderAsync();
                    while (await reader.ReadAsync())
                    {
                        rows.Add((reader.IsDBNull(0) ? null : reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1)));
                    }

                    return rows;
                }
                finally
                {
                    await ExecuteAsync(DocumentNumberMigration.DropFunctionSql);
                }
            }
            finally
            {
                await connection.CloseAsync();
            }
        });

    [Fact]
    public async Task 番号の列は6桁と7桁を8桁にして番号の形でない値は直さない()
    {
        string?[] numbers = ["SL000123", "SL1234567", "RC999999", "SL00000123", "SL123", "XX000123", "SL12345A", null];
        var rows = await RunAsync(
            [.. numbers.Select(n => (n, (string?)null))],
            DocumentNumberMigration.NumberUpSql("#t", "Num"), DocumentNumberMigration.TextSql("#t", "Txt", 200, 8));

        Assert.Equal(
            ["SL00000123", "SL01234567", "RC00999999", "SL00000123", "SL123", "XX000123", "SL12345A", null],
            rows.Select(r => r.Num));
    }

    [Fact]
    public async Task 文章の中の番号は6桁と7桁を8桁にして語の途中や番号でない数字は直さない()
    {
        string[] texts =
        [
            "入金 RC000001",
            "入金の取消 RC000002（元 RC000001）",
            "売上の取消 SL000003（元伝票 SL1234567）",
            "XSL000123 と ISL000124",
            "SL12345 と SL123456789 と sl000123",
            "全角 SL１２３４５６",
            "SL000123",
            "番号なし",
        ];
        var rows = await RunAsync(
            [.. texts.Select(t => ((string?)null, (string?)t))],
            DocumentNumberMigration.NumberUpSql("#t", "Num"), DocumentNumberMigration.TextSql("#t", "Txt", 200, 8));

        Assert.Equal(
            [
                "入金 RC00000001",
                "入金の取消 RC00000002（元 RC00000001）",
                "売上の取消 SL00000003（元伝票 SL01234567）",
                "XSL000123 と ISL000124",
                "SL12345 と SL123456789 と sl000123",
                "全角 SL１２３４５６",
                "SL00000123",
                "番号なし",
            ],
            rows.Select(r => r.Txt));
    }

    [Fact]
    public async Task 直すと列の長さを超える文章は直さずに残す()
    {
        var full = new string('あ', 192) + "SO000123";
        var fits = new string('あ', 190) + "SO000123";
        var rows = await RunAsync(
            [(null, full), (null, fits)],
            DocumentNumberMigration.NumberUpSql("#t", "Num"), DocumentNumberMigration.TextSql("#t", "Txt", 200, 8));

        Assert.Equal(full, rows[0].Txt);
        Assert.Equal(new string('あ', 190) + "SO00000123", rows[1].Txt);
    }

    [Fact]
    public async Task 戻す向きは0から始まる8桁だけを6桁に戻し100万以上の番号は残す()
    {
        string?[] numbers = ["SL00000123", "SL01234567", "SL12345678", "SL00000000", "SL000123", null];
        var rows = await RunAsync(
            [.. numbers.Select(n => (n, n is null ? null : $"入金 {n} の取消"))],
            DocumentNumberMigration.NumberDownSql("#t", "Num"), DocumentNumberMigration.TextSql("#t", "Txt", 200, 6));

        Assert.Equal(["SL000123", "SL1234567", "SL12345678", "SL000000", "SL000123", null], rows.Select(r => r.Num));
        Assert.Equal(
            ["入金 SL000123 の取消", "入金 SL1234567 の取消", "入金 SL12345678 の取消", "入金 SL000000 の取消", "入金 SL000123 の取消", null],
            rows.Select(r => r.Txt));
    }
}
