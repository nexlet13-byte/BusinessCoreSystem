using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Domain.Inventory;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Inventory;

/// <summary>受払簿の並び順。</summary>
public enum InventoryMovementOrder
{
    /// <summary>日付の順（同じ日付は登録の順）。</summary>
    ByDate = 1,

    /// <summary>
    /// 登録の順。在庫の更新（移動平均の単価の決まり方）と同じ順。
    /// 期間で絞ると、途中の残は、その登録の時点の在庫とは限らない（期間の外の受払が、残に入らないため）。
    /// </summary>
    ByRegistration = 2,
}

/// <summary>受払簿の検索条件。</summary>
/// <param name="ProductId">商品の Id（受払簿は商品ごとに見る）。</param>
/// <param name="WarehouseId">倉庫の Id（空なら全倉庫の合計）。</param>
/// <param name="From">期間の始まり（空なら最初から）。</param>
/// <param name="To">期間の終わり（空なら最後まで）。</param>
/// <param name="Order">並び順。</param>
/// <param name="Page">ページ番号。</param>
public sealed record InventoryMovementSearch(
    int ProductId, int? WarehouseId = null, DateOnly? From = null, DateOnly? To = null,
    InventoryMovementOrder Order = InventoryMovementOrder.ByDate, int Page = 1);

/// <summary>受払簿の1行。</summary>
/// <param name="Id">受払の Id（登録の順）。</param>
/// <param name="Date">受払の日付。</param>
/// <param name="WarehouseName">倉庫名（コード付き）。</param>
/// <param name="Kind">受払の種類。</param>
/// <param name="DocumentNumber">元の伝票番号。</param>
/// <param name="LineNo">元の伝票の行番号。</param>
/// <param name="OpeningId">元が開始在庫のときの、その Id（詳細へのリンク用）。</param>
/// <param name="ReceivingId">元が入荷（と入荷の取消）のときの、その Id（詳細へのリンク用）。</param>
/// <param name="Quantity">数量（基準単位。入庫はプラス、払出はマイナス）。</param>
/// <param name="Amount">評価額（入庫はプラス、払出はマイナス）。</param>
/// <param name="BalanceQuantity">この行までの数量の残（表示の順に積み上げる）。</param>
/// <param name="BalanceAmount">この行までの評価額の残。</param>
/// <param name="SalesSlipId">元が出荷・売上伝票（出荷と出荷の戻し）のときの、その Id（詳細へのリンク用）。</param>
/// <param name="PurchaseReturnId">元が仕入返品（と返品の取消）のときの、その Id（詳細へのリンク用）。</param>
public sealed record InventoryMovementRow(
    long Id, DateOnly Date, string WarehouseName, InventoryMovementKind Kind, string DocumentNumber, int LineNo, int? OpeningId, int? ReceivingId,
    decimal Quantity, decimal Amount, decimal BalanceQuantity, decimal BalanceAmount, int? SalesSlipId = null, int? PurchaseReturnId = null);

/// <summary>受払簿の結果。</summary>
/// <param name="ProductCode">商品コード。</param>
/// <param name="ProductName">商品名。</param>
/// <param name="UnitName">基準単位の名称。</param>
/// <param name="Rows">1ページ分の行。</param>
/// <param name="CarryQuantity">期間の前までの数量（前残）。</param>
/// <param name="CarryAmount">期間の前までの評価額（前残）。</param>
/// <param name="InQuantity">期間の入庫の数量の合計。</param>
/// <param name="InAmount">期間の入庫の評価額の合計。</param>
/// <param name="OutQuantity">期間の払出の数量の合計（マイナス）。</param>
/// <param name="OutAmount">期間の払出の評価額の合計（マイナス）。</param>
public sealed record InventoryMovementResult(
    string ProductCode, string ProductName, string UnitName, PagedResult<InventoryMovementRow> Rows,
    decimal CarryQuantity, decimal CarryAmount, decimal InQuantity, decimal InAmount, decimal OutQuantity, decimal OutAmount)
{
    /// <summary>この商品の在庫単位（在庫単位を決めていなければ基準単位と同じ）。</summary>
    public StockUnitInfo StockUnit { get; init; } = StockUnitInfo.Base;

    /// <summary>期間の終わりの数量（前残 ＋ 入庫 ＋ 払出）。</summary>
    public decimal EndQuantity => CarryQuantity + InQuantity + OutQuantity;

    /// <summary>期間の終わりの評価額。</summary>
    public decimal EndAmount => CarryAmount + InAmount + OutAmount;
}

/// <summary>受払簿（商品ごとの在庫の受払の一覧）。</summary>
/// <param name="db">データベース。</param>
public sealed class InventoryMovementService(IAppDbContext db)
{
    /// <summary>一覧の1ページの件数。</summary>
    private const int PageSize = 100;

    /// <summary>
    /// 商品の受払を、日付または登録の順に並べ、行ごとに残を積み上げて返す。
    /// 倉庫を指定しないときは、全倉庫の合計の残になる。
    /// </summary>
    /// <param name="search">検索条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>受払簿。商品がなければ null。</returns>
    public async Task<InventoryMovementResult?> SearchAsync(InventoryMovementSearch search, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(search);
        var product = await (from p in db.Products.AsNoTracking()
                             join u in db.Units.AsNoTracking() on p.UnitId equals u.Id
                             where p.Id == search.ProductId
                             select new { p.Code, p.Name, UnitName = u.Name }).SingleOrDefaultAsync(ct);
        if (product is null)
        {
            return null;
        }

        var all = db.InventoryMovements.AsNoTracking().Where(m => m.ProductId == search.ProductId);
        if (search.WarehouseId is { } warehouseId)
        {
            all = all.Where(m => m.WarehouseId == warehouseId);
        }

        var from = search.From ?? DateOnly.MinValue;
        var to = search.To ?? DateOnly.MaxValue;
        var range = all.Where(m => m.MovementDate >= from && m.MovementDate <= to);

        // 前残・入庫・払出・件数を、1回の問い合わせで求める（読み取りの時点をそろえ、往復も減らす）。
        var sums = await all.GroupBy(_ => 1).Select(g => new
        {
            CarryQuantity = g.Where(m => m.MovementDate < from).Sum(m => (decimal?)m.Quantity),
            CarryAmount = g.Where(m => m.MovementDate < from).Sum(m => (decimal?)m.Amount),
            InQuantity = g.Where(m => m.MovementDate >= from && m.MovementDate <= to && m.Quantity > 0).Sum(m => (decimal?)m.Quantity),
            InAmount = g.Where(m => m.MovementDate >= from && m.MovementDate <= to && m.Quantity > 0).Sum(m => (decimal?)m.Amount),
            OutQuantity = g.Where(m => m.MovementDate >= from && m.MovementDate <= to && m.Quantity < 0).Sum(m => (decimal?)m.Quantity),
            OutAmount = g.Where(m => m.MovementDate >= from && m.MovementDate <= to && m.Quantity < 0).Sum(m => (decimal?)m.Amount),
            Count = g.Count(m => m.MovementDate >= from && m.MovementDate <= to),
        }).SingleOrDefaultAsync(ct);
        var carryQuantity = sums?.CarryQuantity ?? 0;
        var carryAmount = sums?.CarryAmount ?? 0;
        var total = sums?.Count ?? 0;

        var ordered = search.Order == InventoryMovementOrder.ByRegistration
            ? range.OrderBy(m => m.Id)
            : range.OrderBy(m => m.MovementDate).ThenBy(m => m.Id);
        // 最後のページより先を指定されたときは、最後のページにする（件数が多すぎる指定で、問い合わせの範囲が桁あふれしないように）。
        var page = Math.Clamp(search.Page, 1, Math.Max(1, (total + PageSize - 1) / PageSize));

        // 前のページまでの積み上げ（このページの最初の行の残の元になる）。
        var before = (page - 1) * PageSize;
        var skippedQuantity = 0m;
        var skippedAmount = 0m;
        if (before > 0)
        {
            var skipped = await ordered.Take(before).GroupBy(_ => 1).Select(g => new { Quantity = g.Sum(m => m.Quantity), Amount = g.Sum(m => m.Amount) }).SingleAsync(ct);
            skippedQuantity = skipped.Quantity;
            skippedAmount = skipped.Amount;
        }

        var items = await (from m in ordered.Skip(before).Take(PageSize)
                           join w in db.Warehouses.AsNoTracking() on m.WarehouseId equals w.Id
                           select new
                           {
                               m.Id, m.MovementDate, WarehouseName = w.Code + " " + w.Name, m.Kind, m.DocumentNumber, m.LineNo, m.Quantity, m.Amount,
                               OpeningId = db.InventoryOpenings.Where(o => o.OpeningNumber == m.DocumentNumber).Select(o => (int?)o.Id).FirstOrDefault(),
                               ReceivingId = db.Receivings.Where(r => r.ReceivingNumber == m.DocumentNumber).Select(r => (int?)r.Id).FirstOrDefault(),
                               SalesSlipId = db.SalesSlips.Where(s => s.SlipNumber == m.DocumentNumber).Select(s => (int?)s.Id).FirstOrDefault(),
                               PurchaseReturnId = db.PurchaseReturns.Where(s => s.ReturnNumber == m.DocumentNumber).Select(s => (int?)s.Id).FirstOrDefault(),
                           }).ToListAsync(ct);

        var balanceQuantity = carryQuantity + skippedQuantity;
        var balanceAmount = carryAmount + skippedAmount;
        var rows = new List<InventoryMovementRow>(items.Count);
        foreach (var i in items)
        {
            balanceQuantity += i.Quantity;
            balanceAmount += i.Amount;
            rows.Add(new InventoryMovementRow(
                i.Id, i.MovementDate, i.WarehouseName, i.Kind, i.DocumentNumber, i.LineNo, i.OpeningId, i.ReceivingId, i.Quantity, i.Amount, balanceQuantity, balanceAmount, i.SalesSlipId, i.PurchaseReturnId));
        }

        var stock = await StockUnitInfo.LoadAsync(db, [product.Code], ct);
        return new InventoryMovementResult(
            product.Code, product.Name, product.UnitName, new PagedResult<InventoryMovementRow>(rows, page, PageSize, total),
            carryQuantity, carryAmount, sums?.InQuantity ?? 0, sums?.InAmount ?? 0, sums?.OutQuantity ?? 0, sums?.OutAmount ?? 0)
        {
            StockUnit = stock.GetValueOrDefault(product.Code, StockUnitInfo.Base),
        };
    }
}
