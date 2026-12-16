using BusinessCore.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>
/// 結合テストの共通の土台。アプリ全体を起動したファクトリを持ち、
/// サービスやデータベースを、テストごとに新しいスコープで使うための部品を提供する。
/// </summary>
/// <param name="factory">アプリ全体を起動するテスト用ファクトリ。</param>
public abstract class IntegrationTestBase(BusinessCoreWebFactory factory)
{
    /// <summary>アプリ全体を起動するテスト用ファクトリ。</summary>
    protected BusinessCoreWebFactory Factory { get; } = factory;

    /// <summary>新しいスコープを作り、そのサービスを使って処理を実行する。</summary>
    /// <typeparam name="T">処理の結果の型。</typeparam>
    /// <param name="action">サービスの提供元を受け取る処理。</param>
    /// <returns>処理の結果。</returns>
    protected async Task<T> WithAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    /// <summary>新しいスコープを作り、データベースに対して処理を実行する。</summary>
    /// <typeparam name="T">処理の結果の型。</typeparam>
    /// <param name="query">データベースを受け取る処理。</param>
    /// <returns>処理の結果。</returns>
    protected Task<T> DbAsync<T>(Func<BusinessCoreDbContext, Task<T>> query)
        => WithAsync(sp => query(sp.GetRequiredService<BusinessCoreDbContext>()));
}
