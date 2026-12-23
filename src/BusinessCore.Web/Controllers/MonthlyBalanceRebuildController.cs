using BusinessCore.Application.Accounting;
using BusinessCore.Application.Common;
using BusinessCore.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>
/// 残高再計算。月次残高と仕訳の食い違いを照合し、仕訳から月次残高を作り直す。管理者だけが使える
/// （EF を通らない変更や障害のあとに使う、全仕訳を読み直す重い操作のため、権限の機能は作らない）。
/// </summary>
[Authorize(Roles = Roles.Admin)]
public sealed class MonthlyBalanceRebuildController(IMonthlyBalanceMaintenance maintenance) : AppController
{
    /// <summary>照合の結果を表示する（何も変えない）。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画面。</returns>
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
        => View(await maintenance.CheckAsync(ct));

    /// <summary>仕訳から月次残高を作り直す。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>成功したら照合の画面。排他が取れないなど、できなかったときは、エラーを出した画面。</returns>
    [HttpPost]
    public async Task<IActionResult> Rebuild(CancellationToken ct)
    {
        MonthlyBalanceRebuildResult? result = null;
        if (!await TryExecuteAsync(async () => result = await maintenance.RebuildAsync(ct)))
        {
            return View(nameof(Index), await maintenance.CheckAsync(ct));
        }

        SetSuccessMessage($"月次残高を作り直しました（{result!.RowsBefore:N0} 行 → {result.RowsAfter:N0} 行、食い違っていた行 {result.Fixed:N0} 行）。");
        return RedirectToAction(nameof(Index));
    }
}
