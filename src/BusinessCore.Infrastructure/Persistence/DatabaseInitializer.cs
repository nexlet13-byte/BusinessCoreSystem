using BusinessCore.Infrastructure.Persistence.Seed;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BusinessCore.Infrastructure.Persistence;

/// <summary>起動時のデータベースの準備。</summary>
public static partial class DatabaseInitializer
{
    [LoggerMessage(Level = LogLevel.Error, Message = "デモ用の取引データを作成できませんでした。途中まで作られている場合は、DB を作り直してください。")]
    private static partial void LogDemoDataFailed(ILogger logger, Exception exception);

    /// <summary>
    /// 起動時のデータベース準備。
    /// Database:MigrateOnStartup … マイグレーションを適用する（ローカル開発用。本番は CI/CD で適用する）。
    /// Database:SeedSampleData … サンプルの得意先・商品を入れる（デモ環境用）。
    /// Database:SeedDemoData … 受注から請求までのデモ用の取引を入れる（受注が1件もない場合だけ）。
    /// Database:SeedDemoHistory … SeedDemoData が true のとき、デモ用の取引の前に過去2年分の履歴も入れる（前年同期比などの確認用。取引がまだない場合だけ）。
    /// </summary>
    /// <param name="services">サービスの提供元。</param>
    /// <param name="configuration">アプリの設定。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public static async Task InitializeDatabaseAsync(this IServiceProvider services, IConfiguration configuration, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>();

        if (configuration.GetValue<bool>("Database:MigrateOnStartup"))
        {
            // 移行には、大量のデータを書き換えるものがある（伝票番号の桁をそろえる移行など）ので、移行の間だけ、問い合わせの待ち時間を長くする。
            db.Database.SetCommandTimeout(TimeSpan.FromMinutes(30));
            try
            {
                await db.Database.MigrateAsync(ct);
            }
            finally
            {
                db.Database.SetCommandTimeout((int?)null);
            }
        }

        var seeder = scope.ServiceProvider.GetRequiredService<DataSeeder>();
        await seeder.SeedAsync(includeSampleData: configuration.GetValue<bool>("Database:SeedSampleData"), ct);

        if (configuration.GetValue<bool>("Database:SeedDemoData"))
        {
            // デモ用の取引は無くても使えるので、作成に失敗しても起動は続ける。
            try
            {
                await services.GetRequiredService<DemoDataSeeder>().SeedAsync(includeHistory: configuration.GetValue<bool>("Database:SeedDemoHistory"), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogDemoDataFailed(services.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(DatabaseInitializer)), ex);
            }
        }
    }
}
