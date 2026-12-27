using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Inventory;

/// <summary>
/// 移動平均法の払出額の計算。在庫は「数量」と「評価額（円）」を持ち、単価は持たない（単価で持つと丸めの誤差がたまる）。
/// </summary>
public static class MovingAverage
{
    /// <summary>数量の小数の桁数（DB の <c>decimal(18,5)</c> に合わせる）。</summary>
    public const int QuantityDecimalPlaces = 5;

    /// <summary>数量の上限。</summary>
    public const decimal MaxQuantity = 999_999_999m;

    /// <summary>評価額（円）の上限。</summary>
    public const decimal MaxAmount = 999_999_999_999m;

    /// <summary>
    /// 払い出す数量の評価額を求める。<c>評価額 × 払出数量 ÷ 在庫数量</c> を、円未満は四捨五入（0.5 は切り上げ。SQL の <c>ROUND</c> と同じ）で丸める。
    /// 全量を払い出すときは、評価額をそのまま払い出す（丸めの差が残らないように）。
    /// </summary>
    /// <param name="onHandQuantity">払い出す前の在庫数量。</param>
    /// <param name="onHandAmount">払い出す前の評価額。</param>
    /// <param name="issueQuantity">払い出す数量。</param>
    /// <returns>払出の評価額（原価）。</returns>
    /// <exception cref="DomainException">数量が0以下のとき、または在庫が足りないとき。</exception>
    public static decimal IssueAmount(decimal onHandQuantity, decimal onHandAmount, decimal issueQuantity)
    {
        if (issueQuantity <= 0)
        {
            throw new DomainException("払い出す数量は0より大きくしてください。");
        }

        if (issueQuantity > onHandQuantity)
        {
            throw new DomainException("在庫が足りません。");
        }

        return issueQuantity == onHandQuantity
            ? onHandAmount
            : decimal.Round(onHandAmount * issueQuantity / onHandQuantity, 0, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// 数量の入力を確かめる（0より大きく、小数5桁まで、上限以内）。
    /// </summary>
    /// <param name="quantity">数量。</param>
    /// <returns>正しければ true。</returns>
    public static bool IsValidQuantity(decimal quantity)
        => quantity > 0 && quantity <= MaxQuantity && decimal.Round(quantity, QuantityDecimalPlaces) == quantity;

    /// <summary>
    /// 評価額の入力を確かめる（0以上、円単位、上限以内）。
    /// </summary>
    /// <param name="amount">評価額。</param>
    /// <returns>正しければ true。</returns>
    public static bool IsValidAmount(decimal amount)
        => amount >= 0 && amount <= MaxAmount && decimal.Truncate(amount) == amount;
}
