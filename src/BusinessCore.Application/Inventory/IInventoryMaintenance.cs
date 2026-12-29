namespace BusinessCore.Application.Inventory;

/// <summary>在庫と受払の食い違い1行（商品・倉庫・ロットごと）。</summary>
/// <param name="ProductCode">商品コード。</param>
/// <param name="ProductName">商品名。</param>
/// <param name="WarehouseCode">倉庫コード。</param>
/// <param name="WarehouseName">倉庫名。</param>
/// <param name="LotId">ロットの Id（ロットなしは 0）。</param>
/// <param name="BalanceQuantity">在庫の数量（基準単位）。行がなければ 0。</param>
/// <param name="BalanceAmount">在庫の評価額。行がなければ 0。</param>
/// <param name="MovementQuantity">受払の数量の合計。</param>
/// <param name="MovementAmount">受払の金額の合計。</param>
public sealed record InventoryMismatch(
    string ProductCode, string ProductName, string WarehouseCode, string WarehouseName, int LotId,
    decimal BalanceQuantity, decimal BalanceAmount, decimal MovementQuantity, decimal MovementAmount);

/// <summary>在庫の照合の結果。</summary>
/// <param name="BalanceRows">在庫の行数。</param>
/// <param name="MismatchCount">受払の合計と食い違う行の数。</param>
/// <param name="Mismatches">食い違う行（画面に出す分だけ。多いときは先頭から）。</param>
/// <param name="BalanceAmount">在庫の評価額の合計。</param>
/// <param name="LedgerAmount">「商品」勘定の残高（借方 − 貸方）。</param>
/// <param name="PendingCost">出荷済みで売上原価に計上していない（検収待ちの）原価。出荷した在庫管理品のうち、検収基準で検収前の伝票の払出原価の合計。</param>
public sealed record InventoryCheck(
    int BalanceRows, int MismatchCount, IReadOnlyList<InventoryMismatch> Mismatches, decimal BalanceAmount, decimal LedgerAmount, decimal PendingCost = 0)
{
    /// <summary>「商品」勘定の残高から、在庫の評価額と検収待ちの原価を引いた差（0なら一致）。</summary>
    public decimal AccountDifference => LedgerAmount - BalanceAmount - PendingCost;

    /// <summary>「商品」勘定の残高が、在庫の評価額と検収待ちの原価の合計と一致するか。</summary>
    public bool IsAccountMatched => AccountDifference == 0;

    /// <summary>受払とも勘定とも一致しているか。</summary>
    public bool IsMatched => MismatchCount == 0 && IsAccountMatched;
}

/// <summary>在庫の作り直しの結果。</summary>
/// <param name="RowsBefore">作り直す前の在庫の行数。</param>
/// <param name="RowsAfter">作り直した後の在庫の行数（数量も評価額も 0 の行は作らない）。</param>
/// <param name="Fixed">作り直しで直った（受払と食い違っていた）行の数。</param>
public sealed record InventoryRebuildResult(int RowsBefore, int RowsAfter, int Fixed);

/// <summary>
/// 在庫の保守（残高再計算の画面から使う）。在庫は受払の合計から求められる集計で、受払が正。
/// EF を通らない変更（SQL での直接の修正など）や障害で、在庫が受払とずれたときに、照合して作り直す。
/// </summary>
public interface IInventoryMaintenance
{
    /// <summary>在庫と受払の合計、「商品」勘定と在庫の評価額を突き合わせる（何も変えない）。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>照合の結果。</returns>
    Task<InventoryCheck> CheckAsync(CancellationToken ct = default);

    /// <summary>
    /// 受払から在庫を作り直す。作り直しの間、在庫や仕訳を含む保存は待たされる（月次残高の作り直しと同じロックを使う。待ちきれなければ「再計算中」のエラー）。
    /// 受払の合計がマイナスになる組や、数量の合計が0なのに金額が残る組があるときは、在庫の制約に反するので、作り直さずにエラーにする（何も変えない）。
    /// </summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>作り直しの結果。</returns>
    Task<InventoryRebuildResult> RebuildAsync(CancellationToken ct = default);
}
