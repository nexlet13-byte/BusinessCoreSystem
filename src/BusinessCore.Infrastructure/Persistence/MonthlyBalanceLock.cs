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

    /// <summary>ロックを待つ時間（ミリ秒）。コマンドの待ち時間（既定30秒）より短くして、待ちきれなければ分かりやすいエラーにする。テストで短くする。</summary>
    internal static int TimeoutMilliseconds { get; set; } = 20_000;

    /// <summary>保存のために共有ロックを取る。作り直し中は待ち、待ちきれなければ例外にする。</summary>
    /// <param name="db">データベース（トランザクションが開いていること）。</param>
    /// <param name="ct">キャンセルの通知。</param>
    /// <returns>非同期の処理。</returns>
    /// <exception cref="DomainException">残高の再計算中で、待ちきれなかったとき。</exception>
    public static async Task AcquireSharedAsync(DbContext db, CancellationToken ct)
        => Check(await ExecuteAsync(db, "Shared", ct), "月次残高の再計算中のため、仕訳を保存できません。しばらくしてからやり直してください。");

    /// <summary>保存のために共有ロックを取る（同期版）。</summary>
    /// <param name="db">データベース（トランザクションが開いていること）。</param>
    /// <exception cref="DomainException">残高の再計算中で、待ちきれなかったとき。</exception>
    public static void AcquireShared(DbContext db)
        => Check(Execute(db, "Shared"), "月次残高の再計算中のため、仕訳を保存できません。しばらくしてからやり直してください。");

    /// <summary>作り直しのために排他ロックを取る。仕訳を含む保存が終わるまで待ち、待ちきれなければ例外にする。</summary>
    /// <param name="db">データベース（トランザクションが開いていること）。</param>
    /// <param name="ct">キャンセルの通知。</param>
    /// <returns>非同期の処理。</returns>
    /// <exception cref="DomainException">仕訳を保存している処理が終わらず、待ちきれなかったとき。</exception>
    public static async Task AcquireExclusiveAsync(DbContext db, CancellationToken ct)
        => Check(await ExecuteAsync(db, "Exclusive", ct), "仕訳を保存している処理が終わらないため、月次残高を作り直せません。しばらくしてからやり直してください。");

    /// <summary>戻り値（0以上が成功）を確かめる。</summary>
    /// <param name="result">sp_getapplock の戻り値。</param>
    /// <param name="message">取れなかったときのメッセージ。</param>
    private static void Check(int result, string message)
    {
        if (result < 0)
        {
            throw new DomainException(message);
        }
    }

    /// <summary>sp_getapplock を実行して戻り値を返す。</summary>
    /// <param name="db">データベース。</param>
    /// <param name="mode">ロックのモード（Shared か Exclusive）。</param>
    /// <param name="ct">キャンセルの通知。</param>
    /// <returns>戻り値（0・1は取得、負は取得できなかった）。</returns>
    private static async Task<int> ExecuteAsync(DbContext db, string mode, CancellationToken ct)
    {
        using var command = Create(db, mode, out var result);
        await command.ExecuteNonQueryAsync(ct);
        return (int)result.Value!;
    }

    /// <summary>sp_getapplock を実行して戻り値を返す（同期版）。</summary>
    /// <param name="db">データベース。</param>
    /// <param name="mode">ロックのモード（Shared か Exclusive）。</param>
    /// <returns>戻り値（0・1は取得、負は取得できなかった）。</returns>
    private static int Execute(DbContext db, string mode)
    {
        using var command = Create(db, mode, out var result);
        command.ExecuteNonQuery();
        return (int)result.Value!;
    }

    /// <summary>現在のトランザクションで sp_getapplock を実行するコマンドを作る。</summary>
    /// <param name="db">データベース。</param>
    /// <param name="mode">ロックのモード。</param>
    /// <param name="result">戻り値を受け取るパラメーター。</param>
    /// <returns>コマンド。</returns>
    private static DbCommand Create(DbContext db, string mode, out DbParameter result)
    {
        var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandType = CommandType.StoredProcedure;
        command.CommandText = "sp_getapplock";
        Add(command, "@Resource", DbType.String, Resource);
        Add(command, "@LockMode", DbType.String, mode);
        Add(command, "@LockOwner", DbType.String, "Transaction");
        Add(command, "@LockTimeout", DbType.Int32, TimeoutMilliseconds);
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
