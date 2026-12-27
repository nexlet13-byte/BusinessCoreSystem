using System.Data;
using BusinessCore.Application.Abstractions;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Inventory;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace BusinessCore.Infrastructure.Persistence;

/// <summary>
/// 在庫の台帳（<c>InventoryBalances</c>）の更新。月次残高と同じ方式で、行ごとにロックを取って数量と評価額を更新する。
/// 呼び出し側が開いたトランザクションの中で使う（<see cref="BusinessCoreDbContext.ExecuteInTransactionAsync{TResult}"/>）。
/// 受払（<see cref="InventoryMovement"/>）は変更の追跡に追加するだけで、呼び出し側の保存と一緒に書かれる。
/// </summary>
/// <param name="db">データベース。</param>
internal sealed class InventoryLedger(BusinessCoreDbContext db) : IInventoryLedger
{
    /// <inheritdoc/>
    public async Task ReceiveAsync(InventoryMovementRequest request, decimal quantity, decimal amount, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!MovingAverage.IsValidQuantity(quantity) || !MovingAverage.IsValidAmount(amount))
        {
            throw new DomainException("入庫の数量は0より大きく、評価額は0以上の円単位にしてください。");
        }

        // 行があれば足し、なければ作る。範囲ロック付きで探すので、同時に同じ行を作ろうとしても重複しない。
        var updated = await db.Database.ExecuteSqlAsync(
            $"UPDATE [InventoryBalances] WITH (UPDLOCK, SERIALIZABLE) SET [Quantity] = [Quantity] + {Qty(quantity)}, [Amount] = [Amount] + {Yen(amount)} WHERE [ProductId] = {request.ProductId} AND [WarehouseId] = {request.WarehouseId} AND [LotId] = {request.LotId}",
            ct);
        if (updated == 0)
        {
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO [InventoryBalances] ([ProductId], [WarehouseId], [LotId], [Quantity], [Amount]) VALUES ({request.ProductId}, {request.WarehouseId}, {request.LotId}, {Qty(quantity)}, {Yen(amount)})",
                ct);
        }

        AddMovement(request, quantity, amount);
    }

    /// <inheritdoc/>
    public async Task<decimal> IssueAsync(InventoryMovementRequest request, decimal quantity, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (quantity <= 0)
        {
            throw new DomainException("払い出す数量は0より大きくしてください。");
        }

        // 行をロックして読み、移動平均で払出額を求めて更新する（ロックを持ったまま更新するので、同時の払出と混ざらない）。
        var (onHandQuantity, onHandAmount) = await ReadForUpdateAsync(request, ct);
        if (quantity > onHandQuantity)
        {
            throw new DomainException($"在庫が足りません（在庫 {onHandQuantity:#,0.#####}、必要 {quantity:#,0.#####}）。");
        }

        var cost = MovingAverage.IssueAmount(onHandQuantity, onHandAmount, quantity);
        await db.Database.ExecuteSqlAsync(
            $"UPDATE [InventoryBalances] SET [Quantity] = [Quantity] - {Qty(quantity)}, [Amount] = [Amount] - {Yen(cost)} WHERE [ProductId] = {request.ProductId} AND [WarehouseId] = {request.WarehouseId} AND [LotId] = {request.LotId}",
            ct);
        AddMovement(request, -quantity, -cost);
        return cost;
    }

    /// <inheritdoc/>
    public async Task RemoveAsync(InventoryMovementRequest request, decimal quantity, decimal amount, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!MovingAverage.IsValidQuantity(quantity) || !MovingAverage.IsValidAmount(amount))
        {
            throw new DomainException("取り消す数量は0より大きく、評価額は0以上の円単位にしてください。");
        }

        // 引いたあとに、数量と評価額がどちらも0以上で、数量が0になるときは評価額も0になる行だけを更新する（在庫の CHECK 制約と同じ条件）。
        var updated = await db.Database.ExecuteSqlAsync(
            $"UPDATE [InventoryBalances] WITH (UPDLOCK, ROWLOCK) SET [Quantity] = [Quantity] - {Qty(quantity)}, [Amount] = [Amount] - {Yen(amount)} WHERE [ProductId] = {request.ProductId} AND [WarehouseId] = {request.WarehouseId} AND [LotId] = {request.LotId} AND [Quantity] >= {Qty(quantity)} AND [Amount] >= {Yen(amount)} AND ([Quantity] > {Qty(quantity)} OR [Amount] = {Yen(amount)})",
            ct);
        if (updated == 0)
        {
            throw new DomainException("在庫が足りないか、登録後に受払があって評価額が合わないため、戻せません。先に、その商品の出荷や払出を取り消してください。");
        }

        AddMovement(request, -quantity, -amount);
    }

    /// <summary>数量の SQL パラメーター（decimal(18,5)）。既定の decimal(18,2) だと送る時点で小数3桁以降が丸まるので、桁を明示する。</summary>
    /// <param name="value">数量。</param>
    /// <returns>パラメーター。</returns>
    private static SqlParameter Qty(decimal value) => new() { SqlDbType = SqlDbType.Decimal, Precision = 18, Scale = 5, Value = value };

    /// <summary>評価額の SQL パラメーター（decimal(18,0)）。</summary>
    /// <param name="value">評価額（円）。</param>
    /// <returns>パラメーター。</returns>
    private static SqlParameter Yen(decimal value) => new() { SqlDbType = SqlDbType.Decimal, Precision = 18, Scale = 0, Value = value };

    /// <summary>在庫の行を更新用にロックして、数量と評価額を読む。行がなければ在庫なし（0）として返す。</summary>
    /// <param name="request">受払の内容。</param>
    /// <param name="ct">キャンセルの通知。</param>
    /// <returns>数量と評価額。</returns>
    private async Task<(decimal Quantity, decimal Amount)> ReadForUpdateAsync(InventoryMovementRequest request, CancellationToken ct)
    {
        using var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = "SELECT [Quantity], [Amount] FROM [InventoryBalances] WITH (UPDLOCK, ROWLOCK) WHERE [ProductId] = @ProductId AND [WarehouseId] = @WarehouseId AND [LotId] = @LotId";
        Add(command, "@ProductId", request.ProductId);
        Add(command, "@WarehouseId", request.WarehouseId);
        Add(command, "@LotId", request.LotId);
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? (reader.GetDecimal(0), reader.GetDecimal(1)) : (0m, 0m);
    }

    /// <summary>コマンドに整数のパラメーターを足す。</summary>
    /// <param name="command">コマンド。</param>
    /// <param name="name">パラメーター名。</param>
    /// <param name="value">値。</param>
    private static void Add(System.Data.Common.DbCommand command, string name, int value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.DbType = DbType.Int32;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }

    /// <summary>受払を、変更の追跡に追加する（呼び出し側の保存と一緒に書かれる）。</summary>
    /// <param name="request">受払の内容。</param>
    /// <param name="quantity">数量（入庫はプラス、払出はマイナス）。</param>
    /// <param name="amount">評価額（入庫はプラス、払出はマイナス）。</param>
    private void AddMovement(InventoryMovementRequest request, decimal quantity, decimal amount)
        => db.InventoryMovements.Add(new InventoryMovement
        {
            MovementDate = request.Date, ProductId = request.ProductId, WarehouseId = request.WarehouseId, LotId = request.LotId,
            Kind = request.Kind, Quantity = quantity, Amount = amount, DocumentNumber = request.DocumentNumber, LineNo = request.LineNo,
        });
}
