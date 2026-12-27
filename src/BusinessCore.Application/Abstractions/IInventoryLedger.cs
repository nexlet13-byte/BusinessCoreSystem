using BusinessCore.Domain.Inventory;

namespace BusinessCore.Application.Abstractions;

/// <summary>
/// 在庫の受払の記録。1回の受払を表す。数量・評価額は、呼び出し側が決めた値（払出は、台帳が移動平均で求める）。
/// </summary>
/// <param name="Kind">受払の種類。</param>
/// <param name="Date">受払の日付。</param>
/// <param name="ProductId">商品の Id。</param>
/// <param name="WarehouseId">倉庫の Id。</param>
/// <param name="DocumentNumber">元になった伝票の番号。</param>
/// <param name="LineNo">元になった伝票の行番号。</param>
/// <param name="LotId">ロットの Id（ロットなしは 0）。</param>
public sealed record InventoryMovementRequest(
    InventoryMovementKind Kind, DateOnly Date, int ProductId, int WarehouseId, string DocumentNumber, int LineNo,
    int LotId = InventoryBalance.NoLot);

/// <summary>
/// 在庫の台帳（商品 × 倉庫ごとの数量と評価額）の更新窓口。
/// 呼び出しは、<see cref="IAppDbContext.ExecuteInTransactionAsync{T}"/> の中で行う（在庫の更新と、受払・仕訳の保存を同じトランザクションにする）。
/// 在庫を更新したあと、受払は変更の追跡に追加するだけなので、呼び出し側が保存すること。
/// 複数の行を更新するときは、商品、倉庫、ロットの昇順で呼ぶ（デッドロックを避ける）。
/// </summary>
public interface IInventoryLedger
{
    /// <summary>在庫を増やす。行がなければ作る。</summary>
    /// <param name="request">受払の内容。</param>
    /// <param name="quantity">増やす数量（0より大きい）。</param>
    /// <param name="amount">増やす評価額（0以上）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    Task ReceiveAsync(InventoryMovementRequest request, decimal quantity, decimal amount, CancellationToken ct = default);

    /// <summary>
    /// 在庫を減らし、払出の評価額（原価）を返す。移動平均法で求める（全量の払出は評価額をそのまま払い出す）。
    /// </summary>
    /// <param name="request">受払の内容。</param>
    /// <param name="quantity">払い出す数量（0より大きい）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>払出の評価額。</returns>
    /// <exception cref="Domain.Common.DomainException">在庫が足りないとき。</exception>
    Task<decimal> IssueAsync(InventoryMovementRequest request, decimal quantity, CancellationToken ct = default);

    /// <summary>
    /// 入庫を打ち消す。移動平均で求め直さず、<paramref name="quantity"/> と <paramref name="amount"/> をそのまま在庫から引く
    /// （仕訳の赤仕訳と金額を合わせるため）。引いたあとの数量と評価額は、どちらも0以上で、数量が0になるときだけ評価額も0でなければならない。
    /// </summary>
    /// <param name="request">受払の内容。</param>
    /// <param name="quantity">引く数量（0より大きい）。</param>
    /// <param name="amount">引く評価額（0以上）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    /// <exception cref="Domain.Common.DomainException">在庫が足りない、または引くと数量と評価額の釣り合いがとれないとき。</exception>
    Task RemoveAsync(InventoryMovementRequest request, decimal quantity, decimal amount, CancellationToken ct = default);
}
