using System.Data;
using System.Data.Common;
using BusinessCore.Domain.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace BusinessCore.Infrastructure.Persistence;

/// <summary>
/// 月次残高の作り直し（残高再計算）と、仕訳を含む保存の待ち合わせに使うアプリケーションロック（<c>sp_getapplock</c>）。
/// 仕訳を含む保存は共有、作り直しは排他で、保存のトランザクションの最初に取る。ロックはトランザクションの終わりで解放される。
/// 保存が先に月次残高の行をロックしたまま、作り直しが月次残高をロックして保存の仕訳を待つ、というデッドロックを避けるための順番づけ。
/// </summary>
internal static class MonthlyBalanceLock
{
    /// <summary>ロックの名前。</summary>
    private const string Resource = "MonthlyBalances";

    /// <summary>
    /// 保存が共有ロックを待つ時間（ミリ秒）の既定値。作り直しが排他ロックを待つ時間と、作り直しの所要時間（手元の60万伝票で約3.5秒。
    /// 本番の小さな構成ではその何倍か）の合計より長くして、並んで待っていた保存が、作り直しが終わる前に「再計算中」で失敗しないようにする。
    /// </summary>
    internal const int DefaultSharedTimeoutMilliseconds = 25_000;

    /// <summary>
    /// 作り直しが排他ロックを待つ時間（ミリ秒）の既定値。短くする。排他ロックを待っている間は、あとから来た共有ロックの要求（ほかの保存）も、
    /// その後ろに並んで止まるため（待ち時間の間、仕訳を含む保存が全部止まる）。
    /// </summary>
    internal const int DefaultExclusiveTimeoutMilliseconds = 5_000;

    /// <summary>保存が共有ロックを待つ時間（ミリ秒）。テストで短くする。</summary>
    internal static int SharedTimeoutMilliseconds { get; set; } = DefaultSharedTimeoutMilliseconds;

    /// <summary>作り直しが排他ロックを待つ時間（ミリ秒）。テストで短くする。</summary>
    internal static int ExclusiveTimeoutMilliseconds { get; set; } = DefaultExclusiveTimeoutMilliseconds;

    /// <summary>待ち時間を既定値に戻す（テストの後始末）。</summary>
    internal static void ResetTimeouts()
    {
        SharedTimeoutMilliseconds = DefaultSharedTimeoutMilliseconds;
        ExclusiveTimeoutMilliseconds = DefaultExclusiveTimeoutMilliseconds;
    }

    /// <summary>保存が、作り直し中で待ちきれなかったときのメッセージ（月次残高と在庫の作り直しに共通）。</summary>
    private const string SavingMessage = "月次残高や在庫の再計算中のため、保存できません。しばらくしてからやり直してください。";

    /// <summary>保存のために共有ロックを取る。作り直し中は待ち、待ちきれなければ例外にする。</summary>
    /// <param name="db">データベース（トランザクションが開いていること）。</param>
    /// <param name="ct">キャンセルの通知。</param>
    /// <returns>非同期の処理。</returns>
    /// <exception cref="DomainException">残高の再計算中で、待ちきれなかったとき。</exception>
    public static async Task AcquireSharedAsync(DbContext db, CancellationToken ct)
        => Check(await ExecuteAsync(db, "Shared", SharedTimeoutMilliseconds, ct), SavingMessage);

    /// <summary>保存のために共有ロックを取る（同期版）。</summary>
    /// <param name="db">データベース（トランザクションが開いていること）。</param>
    /// <exception cref="DomainException">残高の再計算中で、待ちきれなかったとき。</exception>
    public static void AcquireShared(DbContext db)
        => Check(Execute(db, "Shared", SharedTimeoutMilliseconds), SavingMessage);

    /// <summary>作り直しのために排他ロックを取る。仕訳を含む保存が終わるまで待ち、待ちきれなければ例外にする。</summary>
    /// <param name="db">データベース（トランザクションが開いていること）。</param>
    /// <param name="ct">キャンセルの通知。</param>
    /// <param name="target">作り直すもの（待ちきれなかったときのメッセージに入れる）。</param>
    /// <returns>非同期の処理。</returns>
    /// <exception cref="DomainException">仕訳や在庫を保存している処理が終わらず、待ちきれなかったとき。</exception>
    public static async Task AcquireExclusiveAsync(DbContext db, CancellationToken ct, string target = "月次残高")
        => Check(await ExecuteAsync(db, "Exclusive", ExclusiveTimeoutMilliseconds, ct), $"仕訳や在庫を保存している処理が終わらないため、{target}を作り直せません。しばらくしてからやり直してください。");

    /// <summary>
    /// 戻り値を確かめる。0・1 は取得できた。-1（待ち時間の超過）だけが業務のエラーで、
    /// -2（取り消し）、-3（デッドロックの犠牲）、-999（引数の誤りなど）は、原因が分かるよう、そのままプログラムのエラーにする。
    /// </summary>
    /// <param name="result">sp_getapplock の戻り値。</param>
    /// <param name="message">待ちきれなかったときの利用者向けのメッセージ。</param>
    private static void Check(int result, string message)
    {
        switch (result)
        {
            case >= 0:
                return;
            case -1:
                throw new RetryLaterException(message);
            default:
                throw new InvalidOperationException($"月次残高のアプリケーションロックを取れませんでした（sp_getapplock の戻り値 {result}）。");
        }
    }

    /// <summary>sp_getapplock を実行して戻り値を返す。</summary>
    /// <param name="db">データベース。</param>
    /// <param name="mode">ロックのモード（Shared か Exclusive）。</param>
    /// <param name="timeoutMilliseconds">ロックを待つ時間。</param>
    /// <param name="ct">キャンセルの通知。</param>
    /// <returns>戻り値（0・1は取得、負は取得できなかった）。</returns>
    private static async Task<int> ExecuteAsync(DbContext db, string mode, int timeoutMilliseconds, CancellationToken ct)
    {
        using var command = Create(db, mode, timeoutMilliseconds, out var result);
        await command.ExecuteNonQueryAsync(ct);
        return (int)result.Value!;
    }

    /// <summary>sp_getapplock を実行して戻り値を返す（同期版）。</summary>
    /// <param name="db">データベース。</param>
    /// <param name="mode">ロックのモード（Shared か Exclusive）。</param>
    /// <param name="timeoutMilliseconds">ロックを待つ時間。</param>
    /// <returns>戻り値（0・1は取得、負は取得できなかった）。</returns>
    private static int Execute(DbContext db, string mode, int timeoutMilliseconds)
    {
        using var command = Create(db, mode, timeoutMilliseconds, out var result);
        command.ExecuteNonQuery();
        return (int)result.Value!;
    }

    /// <summary>現在のトランザクションで sp_getapplock を実行するコマンドを作る。</summary>
    /// <param name="db">データベース。</param>
    /// <param name="mode">ロックのモード。</param>
    /// <param name="timeoutMilliseconds">ロックを待つ時間。</param>
    /// <param name="result">戻り値を受け取るパラメーター。</param>
    /// <returns>コマンド。</returns>
    private static DbCommand Create(DbContext db, string mode, int timeoutMilliseconds, out DbParameter result)
    {
        var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandType = CommandType.StoredProcedure;
        command.CommandText = "sp_getapplock";

        // ロックの待ち時間が、コマンドの待ち時間より先に来るようにする（先にコマンドが切れると、業務のエラーではなく接続のエラーになる）。
        command.CommandTimeout = Math.Max(db.Database.GetCommandTimeout() ?? 30, (timeoutMilliseconds / 1000) + 10);
        Add(command, "@Resource", DbType.String, Resource);
        Add(command, "@LockMode", DbType.String, mode);
        Add(command, "@LockOwner", DbType.String, "Transaction");
        Add(command, "@LockTimeout", DbType.Int32, timeoutMilliseconds);
        result = command.CreateParameter();
        result.ParameterName = "@Result";
        result.DbType = DbType.Int32;
        result.Direction = ParameterDirection.ReturnValue;
        command.Parameters.Add(result);
        return command;
    }

    /// <summary>コマンドに入力パラメーターを足す。</summary>
    /// <param name="command">コマンド。</param>
    /// <param name="name">パラメーター名。</param>
    /// <param name="type">型。</param>
    /// <param name="value">値。</param>
    private static void Add(DbCommand command, string name, DbType type, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.DbType = type;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }
}
