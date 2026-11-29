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

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();

        if (_container is not null)
        {
            await _container.DisposeAsync();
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
    }
}
