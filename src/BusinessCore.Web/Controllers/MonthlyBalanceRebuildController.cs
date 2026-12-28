using BusinessCore.Application.Accounting;
using BusinessCore.Application.Common;
using BusinessCore.Application.Inventory;
using BusinessCore.Web.Infrastructure;
using BusinessCore.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>
/// 残高再計算。月次残高と仕訳の食い違い、在庫と受払の食い違い、「商品」勘定と在庫の評価額の差を照合し、
/// 仕訳から月次残高を、受払から在庫を作り直す。管理者だけが使える
/// （EF を通らない変更や障害のあとに使う、全件を読み直す重い操作のため、権限の機能は作らない）。
/// </summary>
/// <param name="maintenance">月次残高の保守。</param>
/// <param name="inventory">在庫の保守。</param>
[Authorize(Roles = Roles.Admin)]
public sealed class MonthlyBalanceRebuildController(IMonthlyBalanceMaintenance maintenance, IInventoryMaintenance inventory) : AppController
{
    /// <summary>照合の結果を表示する（何も変えない）。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
        => View(new BalanceRebuildViewModel(await maintenance.CheckAsync(ct), await inventory.CheckAsync(ct)));

    /// <summary>仕訳から月次残高を作り直す。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>照合の画面（成功したら結果、排他が取れないなどできなかったときはエラーを付けて）。</returns>
    [HttpPost]
    public async Task<IActionResult> Rebuild(CancellationToken ct)
    {
        MonthlyBalanceRebuildResult? result = null;
        if (!await TryExecuteAsync(async () => result = await maintenance.RebuildAsync(ct)))
        {
            // 失敗したときは、画面を再表示せず（もう一度の照合は重い）、エラーを付けて照合の画面に戻す。
            SetErrorMessage(string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage)));
            return RedirectToAction(nameof(Index));
        }

        SetSuccessMessage($"月次残高を作り直しました（{result!.RowsBefore:N0} 行 → {result.RowsAfter:N0} 行、食い違っていた行 {result.Fixed:N0} 行）。");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>受払から在庫を作り直す。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>照合の画面（成功したら結果、できなかったときはエラーを付けて）。</returns>
    [HttpPost]
    public async Task<IActionResult> RebuildInventory(CancellationToken ct)
    {
        InventoryRebuildResult? result = null;
        if (!await TryExecuteAsync(async () => result = await inventory.RebuildAsync(ct)))
        {
            SetErrorMessage(string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage)));
            return RedirectToAction(nameof(Index));
        }

        SetSuccessMessage($"在庫を作り直しました（{result!.RowsBefore:N0} 行 → {result.RowsAfter:N0} 行、食い違っていた行 {result.Fixed:N0} 行）。");
        return RedirectToAction(nameof(Index));
    }
}
