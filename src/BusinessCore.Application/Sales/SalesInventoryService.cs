using BusinessCore.Application.Abstractions;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Inventory;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Sales;

/// <summary>
/// 売上伝票と在庫のつなぎ。出荷で在庫管理品を払い出して行の原価を決め、売上原価の仕訳（売上の仕訳とは別）を作る。
/// 出荷の取消・赤伝・訂正では、払い出したときの原価のまま在庫に戻す（今の平均単価で戻さない）。
/// 在庫を動かす呼び出しは、<see cref="IAppDbContext.ExecuteInTransactionAsync{TResult}"/> の中で行う。
/// </summary>
/// <param name="db">データベース。</param>
/// <param name="ledger">在庫の台帳。</param>
/// <param name="numbers">仕訳番号の採番。</param>
public sealed class SalesInventoryService(IAppDbContext db, IInventoryLedger ledger, IDocumentNumberGenerator numbers)
{
    /// <summary>商品のうち、在庫を管理するものの Id を返す。</summary>
    /// <param name="productIds">商品の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>在庫管理品の Id。</returns>
    public async Task<HashSet<int>> StockProductIdsAsync(IEnumerable<int> productIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(productIds);
        var ids = productIds.Distinct().ToList();
        return (await db.Products.AsNoTracking()
            .Where(p => ids.Contains(p.Id) && p.InventoryControl != InventoryControl.None)
            .Select(p => p.Id).ToListAsync(ct)).ToHashSet();
    }

    /// <summary>会社マスタに登録した、出荷元の倉庫の初期値（なければ null）。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>倉庫の Id。</returns>
    public async Task<int?> DefaultWarehouseIdAsync(CancellationToken ct = default)
        => await db.CompanyProfiles.AsNoTracking().OrderBy(p => p.Id).Select(p => p.DefaultWarehouseId).FirstOrDefaultAsync(ct);

    /// <summary>
    /// 出荷する伝票の在庫管理品の行を払い出し、行の原価を決める。在庫管理品の行がなければ何もしない。
    /// 在庫が足りないときはエラー。サンプル・返品の行は、まだ在庫を扱えない（次の機能で対応する）。
    /// </summary>
    /// <param name="slip">出荷の伝票（明細を含む）。</param>
    /// <param name="warehouseId">出荷元の倉庫の Id（空なら会社マスタの既定の倉庫）。</param>
    /// <param name="date">出荷日（受払の日付）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    /// <exception cref="DomainException">倉庫が決まらない・使えないとき、在庫が足りないとき。</exception>
    public async Task IssueAsync(SalesSlip slip, int? warehouseId, DateOnly date, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(slip);
        var stock = await StockProductIdsAsync(slip.Lines.Where(l => l.ProductId != null).Select(l => l.ProductId!.Value), ct);
        var lines = slip.Lines.Where(l => l.ProductId is { } id && stock.Contains(id)).ToList();
        if (lines.Count == 0)
        {
            return;
        }

        if (lines.Any(l => l.Behavior is LineBehavior.Sample or LineBehavior.Return))
        {
            throw new DomainException("在庫管理の商品のサンプル・返品は、まだ出荷で扱えません。");
        }

        // 倉庫の初期値（会社マスタの既定の倉庫）は、出荷の画面の初期値に入れる。空のまま送られたときは、黙って補わず、断る。
        var id = warehouseId ?? throw new DomainException("出荷元の倉庫を選択してください。");
        var warehouse = await db.Warehouses.AsNoTracking().SingleOrDefaultAsync(w => w.Id == id, ct);
        if (warehouse is null || !warehouse.IsActive)
        {
            throw new DomainException("選択した出荷元の倉庫は使えません。");
        }

        slip.SetWarehouse(id);
        // 在庫の行は、商品の昇順で更新する（同時に出荷・入荷しても、行をロックする順番がそろう）。
        foreach (var line in lines.OrderBy(l => l.ProductId).ThenBy(l => l.LineNo))
        {
            var quantity = line.BaseQuantity;
            if (quantity <= 0)
            {
                continue;
            }

            line.CostAmount = await IssueLineAsync(
                new InventoryMovementRequest(InventoryMovementKind.Shipment, date, line.ProductId!.Value, id, slip.SlipNumber, line.LineNo), line, quantity, ct);
            line.CostKind = SalesLineCostKind.StockIssue;
        }
    }

    /// <summary>
    /// 計上した伝票に売上原価の仕訳（借方 売上原価／貸方 商品）を付ける。在庫の払出原価の合計が0なら付けない。
    /// 日付は売上の計上日。
    /// </summary>
    /// <param name="slip">計上済みの伝票。</param>
    /// <param name="date">仕訳の日付（売上の計上日）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task AttachCostJournalAsync(SalesSlip slip, DateOnly date, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(slip);
        var cost = slip.StockCostAmount;
        if (cost == 0)
        {
            return;
        }

        string[] codes = [SystemAccountCodes.CostOfSales, SystemAccountCodes.Merchandise];
        var accounts = await db.Accounts.AsNoTracking().Where(a => codes.Contains(a.Code)).ToDictionaryAsync(a => a.Code, a => a.Id, ct);
        slip.AttachCostJournal(JournalEntry.Create(
            JournalSourceType.SalesCost, await numbers.NextAsync(DocumentType.Journal, ct), date, $"売上原価 {slip.SlipNumber}",
            [
                JournalLine.OfDebit(accounts[SystemAccountCodes.CostOfSales], cost),
                JournalLine.OfCredit(accounts[SystemAccountCodes.Merchandise], cost),
            ]));
    }

    /// <summary>赤伝に、元の伝票の売上原価の仕訳を打ち消した赤仕訳を付ける。元の伝票に売上原価の仕訳がなければ何もしない。</summary>
    /// <param name="original">元の伝票（売上原価の仕訳と、その明細を読み込んでおく）。</param>
    /// <param name="red">赤伝。</param>
    /// <param name="date">赤仕訳の日付（赤伝の日付）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task ReverseCostJournalAsync(SalesSlip original, SalesSlip red, DateOnly date, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(red);
        if (original.CostJournalEntry is not { } journal)
        {
            return;
        }

        red.AttachCostJournal(journal.Reverse(
            await numbers.NextAsync(DocumentType.Journal, ct), date, $"売上原価の取消 {red.SlipNumber}（元伝票 {original.SlipNumber}）"));
    }

    /// <summary>
    /// 払い出した在庫を、出したときの原価のまま倉庫に戻す（出荷の取消・赤伝）。払出のない伝票は何もしない。
    /// </summary>
    /// <param name="original">払出した元の伝票（明細を含む）。</param>
    /// <param name="documentNumber">受払に残す伝票の番号（取消は元の伝票、赤伝は赤伝の番号）。</param>
    /// <param name="date">受払の日付。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task ReturnAsync(SalesSlip original, string documentNumber, DateOnly date, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(original);
        if (original.WarehouseId is not { } warehouseId)
        {
            return;
        }

        foreach (var line in IssuedLines(original))
        {
            await ledger.ReceiveAsync(
                new InventoryMovementRequest(InventoryMovementKind.ShipmentReturn, date, line.ProductId!.Value, warehouseId, documentNumber, line.LineNo),
                line.BaseQuantity, line.CostAmount ?? 0, ct);
        }
    }

    /// <summary>
    /// 訂正で、在庫の動きと訂正後の行の原価を決める。数量が変わらない行は元の原価を引き継ぎ（在庫は動かさない）、
    /// 減った行は減った分だけ元の原価の比例で戻し、増えた行は増えた分だけ今の原価で払い出す。
    /// 呼び出し前に、赤伝と訂正後の伝票を作っておく。
    /// </summary>
    /// <param name="original">訂正前の伝票（明細を含む）。</param>
    /// <param name="red">赤伝。</param>
    /// <param name="corrected">訂正後の伝票。</param>
    /// <param name="date">受払の日付（元の計上日）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task CorrectAsync(SalesSlip original, SalesSlip red, SalesSlip corrected, DateOnly date, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(red);
        ArgumentNullException.ThrowIfNull(corrected);
        if (original.WarehouseId is not { } warehouseId)
        {
            return;
        }

        foreach (var source in IssuedLines(original))
        {
            var target = corrected.Lines.SingleOrDefault(l => l.OrderLineNo == source.OrderLineNo && l.ProductId == source.ProductId);
            var keepQuantity = Math.Min(target?.BaseQuantity ?? 0, source.BaseQuantity);
            var sourceCost = source.CostAmount ?? 0;
            var keepCost = keepQuantity == source.BaseQuantity
                ? sourceCost
                : Math.Round(sourceCost * keepQuantity / source.BaseQuantity, 0, MidpointRounding.AwayFromZero);

            var returnQuantity = source.BaseQuantity - keepQuantity;
            if (returnQuantity > 0)
            {
                await ledger.ReceiveAsync(
                    new InventoryMovementRequest(InventoryMovementKind.ShipmentReturn, date, source.ProductId!.Value, warehouseId, red.SlipNumber, source.LineNo),
                    returnQuantity, sourceCost - keepCost, ct);
            }

            if (target is null)
            {
                continue;
            }

            var cost = keepCost;
            var extra = target.BaseQuantity - keepQuantity;
            if (extra > 0)
            {
                cost += await IssueLineAsync(
                    new InventoryMovementRequest(InventoryMovementKind.Shipment, date, source.ProductId!.Value, warehouseId, corrected.SlipNumber, target.LineNo), target, extra, ct);
            }

            target.CostAmount = cost;
            target.CostKind = SalesLineCostKind.StockIssue;
        }
    }

    /// <summary>1行ぶんの在庫を払い出す。在庫が足りないときは、どの行の商品かが分かる文にして断る。</summary>
    /// <param name="request">受払の内容。</param>
    /// <param name="line">伝票の行。</param>
    /// <param name="quantity">払い出す数量（基準単位）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>払出の評価額。</returns>
    private async Task<decimal> IssueLineAsync(InventoryMovementRequest request, SalesSlipLine line, decimal quantity, CancellationToken ct)
    {
        try
        {
            return await ledger.IssueAsync(request, quantity, ct);
        }
        catch (DomainException ex)
        {
            throw new DomainException($"{line.LineNo}行目「{line.ProductName}」：{ex.Message}");
        }
    }

    /// <summary>払い出した行（在庫の払出原価のある行）を、商品・行番号の順に返す（在庫の行をロックする順番をそろえる）。</summary>
    /// <param name="slip">伝票。</param>
    /// <returns>払い出した行。</returns>
    private static List<SalesSlipLine> IssuedLines(SalesSlip slip)
        => slip.Lines.Where(l => l.CostKind == SalesLineCostKind.StockIssue && l.ProductId != null && l.BaseQuantity > 0)
            .OrderBy(l => l.ProductId).ThenBy(l => l.LineNo).ToList();
}
