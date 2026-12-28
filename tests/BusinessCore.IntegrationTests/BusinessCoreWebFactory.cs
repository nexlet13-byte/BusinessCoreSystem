using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Testcontainers.MsSql;

namespace BusinessCore.IntegrationTests;

/// <summary>
/// 本物の SQL Server に対してアプリ全体を起動するテスト用ファクトリ。
/// ・環境変数 BUSINESSCORE_TEST_CONNECTION があれば、その SQL Server（例：LocalDB）を使う。
/// ・なければ Testcontainers で SQL Server のコンテナを起動する（CI 用。Docker が必要）。
/// テストごとに新しいデータベース名を使い、終了時に削除する。
/// </summary>
public sealed class BusinessCoreWebFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private const string ExternalConnectionVariable = "BUSINESSCORE_TEST_CONNECTION";

    private readonly string _databaseName = $"BusinessCoreTest_{Guid.NewGuid():N}";
    private MsSqlContainer? _container;
    private string _connectionString = string.Empty;

    public async Task InitializeAsync()
    {
        var external = Environment.GetEnvironmentVariable(ExternalConnectionVariable);
        string serverConnection;
        if (!string.IsNullOrWhiteSpace(external))
        {
            serverConnection = external;
        }
        else
        {
            _container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();
            await _container.StartAsync();
            serverConnection = _container.GetConnectionString();
        }

        _connectionString = new SqlConnectionStringBuilder(serverConnection)
        {
            InitialCatalog = _databaseName,
            TrustServerCertificate = true,
        }.ConnectionString;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:BusinessCore", _connectionString);
        builder.UseSetting("Database:MigrateOnStartup", "true");
        builder.UseSetting("Database:SeedSampleData", "true");
        builder.UseSetting("Demo:Enabled", "true");
        builder.UseSetting("Demo:AllowImageUpload", "true");
    }

    /// <summary>このファクトリが使うテスト用データベースの接続文字列（InitializeAsync のあとで使える）。</summary>
    public string ConnectionString => _connectionString;

    /// <summary>
    /// 月次残高が、仕訳から求めた値と一致しているかを調べる（docs/sql/check-monthly-balances.sql）。
    /// </summary>
    /// <param name="connectionString">調べるデータベースの接続文字列。省略すると、このファクトリのデータベース。</param>
    /// <returns>食い違った行の説明。一致していれば空。</returns>
    public async Task<List<string>> MonthlyBalanceMismatchesAsync(string? connectionString = null)
    {
        using var stream = typeof(BusinessCoreWebFactory).Assembly.GetManifestResourceStream("check-monthly-balances.sql")!;
        using var reader = new StreamReader(stream);
        var sql = await reader.ReadToEndAsync();

        await using var connection = new SqlConnection(connectionString ?? _connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var result = new List<string>();
        await using var rows = await command.ExecuteReaderAsync();
        while (await rows.ReadAsync())
        {
            result.Add($"{rows["MonthStart"]:yyyy-MM} 科目{rows["AccountId"]} 得意先{rows["CustomerId"]} 仕入先{rows["SupplierId"]}: 月次残高 借{rows["MonthlyDebit"]}/貸{rows["MonthlyCredit"]}、仕訳 借{rows["JournalDebit"]}/貸{rows["JournalCredit"]}");
        }

        return result;
    }

    /// <summary>
    /// 在庫が、受払の合計と一致しているかを調べる（docs/sql/check-inventory.sql）。
    /// </summary>
    /// <returns>食い違った行の説明。一致していれば空。</returns>
    public async Task<List<string>> InventoryMismatchesAsync()
    {
        using var stream = typeof(BusinessCoreWebFactory).Assembly.GetManifestResourceStream("check-inventory.sql")!;
        using var reader = new StreamReader(stream);
        var sql = await reader.ReadToEndAsync();

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var result = new List<string>();
        await using var rows = await command.ExecuteReaderAsync();
        while (await rows.ReadAsync())
        {
            result.Add($"商品{rows["ProductId"]} 倉庫{rows["WarehouseId"]} ロット{rows["LotId"]}: 在庫 {rows["BalanceQuantity"]}個/{rows["BalanceAmount"]}円、受払の合計 {rows["MovementQuantity"]}個/{rows["MovementAmount"]}円");
        }

        return result;
    }

    /// <summary>参照切れを調べる（docs/sql/check-references.sql）。</summary>
    /// <returns>参照切れの行の説明。なければ空。</returns>
    public async Task<List<string>> BrokenReferencesAsync()
    {
        using var stream = typeof(BusinessCoreWebFactory).Assembly.GetManifestResourceStream("check-references.sql")!;
        using var reader = new StreamReader(stream);
        var sql = await reader.ReadToEndAsync();

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var result = new List<string>();
        await using var rows = await command.ExecuteReaderAsync();
        while (await rows.ReadAsync())
        {
            result.Add($"{rows["TableName"]}.{rows["ColumnName"]} Id={rows["Id"]} → {rows["MissingValue"]}");
        }

        return result;
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        // 全テストが終わった時点で、どの経路で作った仕訳でも月次残高が仕訳と一致していることを確かめる。
        // 後片付けは必ず行い、そのあとで不一致を失敗にする。
        List<string> mismatches = [];
        if (_connectionString.Length > 0)
        {
            try
            {
                mismatches = await MonthlyBalanceMismatchesAsync();
                mismatches.AddRange((await InventoryMismatchesAsync()).Select(m => "在庫：" + m));
            }
            catch (SqlException e) when (e.Number == 4060)
            {
                // データベースがまだ作られていない（アプリを起動しなかったテスト）場合は照合できない。
            }
        }

        await base.DisposeAsync();

        if (_container is not null)
        {
            await _container.DisposeAsync();
            ThrowIfMismatched(mismatches);
            return;
        }

        // 外部の SQL Server を使った場合は、テスト用データベースを削除する。
        SqlConnection.ClearAllPools();
        var master = new SqlConnectionStringBuilder(_connectionString) { InitialCatalog = "master" }.ConnectionString;
        await using var connection = new SqlConnection(master);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            IF DB_ID('{_databaseName}') IS NOT NULL
            BEGIN
                ALTER DATABASE [{_databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                DROP DATABASE [{_databaseName}];
            END
            """;
        await command.ExecuteNonQueryAsync();
        ThrowIfMismatched(mismatches);
    }

    private static void ThrowIfMismatched(List<string> mismatches)
    {
        if (mismatches.Count > 0)
        {
            throw new InvalidOperationException("月次残高が仕訳と、または在庫が受払と一致しません:\n" + string.Join('\n', mismatches.Take(20)));
        }
    }
}
