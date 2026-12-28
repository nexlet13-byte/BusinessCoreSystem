using BusinessCore.Application.Accounting;
using BusinessCore.Application.Inventory;

namespace BusinessCore.Web.Models;

/// <summary>残高再計算の画面（月次残高と在庫の照合の結果）。</summary>
/// <param name="Monthly">月次残高と仕訳の照合。</param>
/// <param name="Inventory">在庫と受払、「商品」勘定の照合。</param>
public sealed record BalanceRebuildViewModel(MonthlyBalanceCheck Monthly, InventoryCheck Inventory);
