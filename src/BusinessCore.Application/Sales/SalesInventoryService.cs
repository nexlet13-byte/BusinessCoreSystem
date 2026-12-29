using BusinessCore.Application.Abstractions;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Inventory;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Sales;

/// <summary>
/// 売上伝票と在庫のつなぎ。出荷・直接売上で在庫管理品を払い出して行の原価を決め、売上原価の仕訳（売上の仕訳とは別）を作る。
/// サンプルは払い出して見本品費にする。返品は、在庫に戻す行は今の平均単価で在庫に入れ（売上原価を減らす）、廃棄する行は在庫も原価も動かさない。
/// 出荷の取消・赤伝・訂正では、動かしたときの原価のまま元に戻す（今の平均単価で戻さない）。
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
    /// 出荷・売上する伝票の在庫管理品の行の在庫を動かし、行の原価を決める。動かす行がなければ何もしない。
    /// 通常の行とサンプルの行は払い出し（在庫が足りないときはエラー）、在庫に戻す返品の行は今の平均単価で入庫する。
    /// 廃棄する返品の行は、在庫も原価も動かさない。
    /// </summary>
    /// <param name="slip">出荷・売上の伝票（明細を含む）。</param>
    /// <param name="warehouseId">出荷元（返品は戻し先）の倉庫の Id。</param>
    /// <param name="date">出荷日（受払の日付）。</param>
    /// <param name="restocksReturn">返品の行を在庫に戻すか（false なら廃棄）を、行ごとに答える。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    /// <exception cref="DomainException">倉庫が決まらない・使えないとき、在庫が足りないとき。</exception>
    public async Task IssueAsync(
        SalesSlip slip, int? warehouseId, DateOnly date, Func<SalesSlipLine, bool> restocksReturn, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(slip);
        ArgumentNullException.ThrowIfNull(restocksReturn);
        var stock = await StockProductIdsAsync(slip.Lines.Where(l => l.ProductId != null).Select(l => l.ProductId!.Value), ct);
        var lines = slip.Lines
            .Where(l => l.ProductId is { } id && stock.Contains(id) && (l.Behavior != LineBehavior.Return || restocksReturn(l)))
            .ToList();
        if (lines.Count == 0)
        {
            return;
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

            if (line.Behavior == LineBehavior.Return)
            {
                var value = await RestockCostAsync(line.ProductId!.Value, id, quantity, ct);
                await ReceiveLineAsync(
                    new InventoryMovementRequest(InventoryMovementKind.ShipmentReturn, date, line.ProductId!.Value, id, slip.SlipNumber, line.LineNo), line, quantity, value, ct);
                line.CostAmount = -value;
            }
            else
            {
                line.CostAmount = await IssueLineAsync(
                    new InventoryMovementRequest(InventoryMovementKind.Shipment, date, line.ProductId!.Value, id, slip.SlipNumber, line.LineNo), line, quantity, ct);
            }

            line.CostKind = SalesLineCostKind.StockIssue;
        }
    }

    /// <summary>
    /// 返品を在庫に戻すときの評価額。倉庫の在庫があれば今の平均単価（評価額 ÷ 数量）で、在庫がなければ商品の原価単価で求め、円未満は四捨五入する。
    /// 在庫の読み取りと入庫の間に、ほかの操作で平均単価が動くことがあるが、評価額は返品を受けた時点の目安なので、ロックはしない。
    /// </summary>
    /// <param name="productId">商品の Id。</param>
    /// <param name="warehouseId">戻し先の倉庫の Id。</param>
    /// <param name="quantity">戻す数量（基準単位）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>戻す評価額。</returns>
    private async Task<decimal> RestockCostAsync(int productId, int warehouseId, decimal quantity, CancellationToken ct)
    {
        var balance = await db.InventoryBalances.AsNoTracking()
            .Where(b => b.ProductId == productId && b.WarehouseId == warehouseId && b.LotId == InventoryBalance.NoLot)
            .Select(b => new { b.Quantity, b.Amount }).FirstOrDefaultAsync(ct);
        if (balance is { Quantity: > 0 })
        {
            return Math.Round(balance.Amount * quantity / balance.Quantity, 0, MidpointRounding.AwayFromZero);
        }

        var costPrice = await db.Products.AsNoTracking().Where(p => p.Id == productId).Select(p => p.CostPrice).SingleAsync(ct);
        return Math.Round(costPrice * quantity, 0, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// 計上した伝票に売上原価の仕訳（借方 売上原価／貸方 商品）を付ける。日付は売上の計上日。
    /// サンプルの原価は見本品費（借方 見本品費／貸方 商品）にする。在庫に戻した返品の原価は、向きを逆にする（借方 商品／貸方 売上原価）。
    /// 動かした原価がなければ付けない。
    /// </summary>
    /// <param name="slip">計上済みの伝票。</param>
    /// <param name="date">仕訳の日付（売上の計上日）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task AttachCostJournalAsync(SalesSlip slip, DateOnly date, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(slip);
        var sample = slip.SampleCostAmount;
        var sales = slip.StockCostAmount - sample;
        var merchandise = sales + sample;
        if (sales == 0 && sample == 0)
        {
            return;
        }

        string[] codes = [SystemAccountCodes.CostOfSales, SystemAccountCodes.SampleExpense, SystemAccountCodes.Merchandise];
        var accounts = await db.Accounts.AsNoTracking().Where(a => codes.Contains(a.Code)).ToDictionaryAsync(a => a.Code, a => a.Id, ct);
        var lines = new List<JournalLine>();
        AddCostLine(lines, accounts[SystemAccountCodes.CostOfSales], sales);
        AddCostLine(lines, accounts[SystemAccountCodes.SampleExpense], sample);
        AddCostLine(lines, accounts[SystemAccountCodes.Merchandise], -merchandise);
        slip.AttachCostJournal(JournalEntry.Create(
            JournalSourceType.SalesCost, await numbers.NextAsync(DocumentType.Journal, ct), date, $"売上原価 {slip.SlipNumber}", lines));
    }

    /// <summary>金額の向きに合わせて、借方（プラス）か貸方（マイナス）の仕訳行を足す。0 は足さない。</summary>
    /// <param name="lines">仕訳の行。</param>
    /// <param name="accountId">勘定科目の Id。</param>
    /// <param name="amount">借方ならプラス、貸方ならマイナスの金額。</param>
    private static void AddCostLine(List<JournalLine> lines, int accountId, decimal amount)
    {
        if (amount > 0)
        {
            lines.Add(JournalLine.OfDebit(accountId, amount));
        }
        else if (amount < 0)
        {
            lines.Add(JournalLine.OfCredit(accountId, -amount));
        }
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
    /// 動かした在庫を、元に戻す（出荷の取消・赤伝）。払い出した行は出したときの原価のまま倉庫に戻し、
    /// 在庫に戻した返品の行は戻した評価額のまま倉庫から引く（足りなければエラー）。在庫を動かしていない伝票は何もしない。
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

        // 同じ商品の中では、戻す行（通常・サンプル）を先に、返品の取消（引く）を後にする（同じ伝票の中で戻る在庫を待たずに断らない）。
        foreach (var line in StockLines(original).OrderBy(l => l.ProductId).ThenBy(l => l.Behavior == LineBehavior.Return).ThenBy(l => l.LineNo))
        {
            if (line.Behavior == LineBehavior.Return)
            {
                await RemoveLineAsync(
                    new InventoryMovementRequest(InventoryMovementKind.Shipment, date, line.ProductId!.Value, warehouseId, documentNumber, line.LineNo),
                    line, line.BaseQuantity, -(line.CostAmount ?? 0), ct);
            }
            else
            {
                await ReceiveLineAsync(
                    new InventoryMovementRequest(InventoryMovementKind.ShipmentReturn, date, line.ProductId!.Value, warehouseId, documentNumber, line.LineNo),
                    line, line.BaseQuantity, line.CostAmount ?? 0, ct);
            }
        }
    }

    /// <summary>
    /// 訂正で、在庫の動きと訂正後の行の原価を決める。数量が変わらない行は元の原価を引き継ぎ（在庫は動かさない）、
    /// 減った行は減った分だけ元の原価の比例で戻し、増えた行は増えた分だけ今の原価で払い出す。
    /// 在庫に戻した返品の行は逆向きで、減った分は戻した評価額の比例で在庫から引き、増えた分は元の行の単価で在庫に入れる。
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

        // 同じ商品の中で、在庫が増える操作（入庫）→ 返品の取消（引く）→ 払出の順に実行する（同じ伝票の中で戻る在庫を待たずに断らない）。
        var operations = new List<(int ProductId, int Phase, int LineNo, Func<Task> Run)>();
        var costs = new Dictionary<SalesSlipLine, decimal>();
        foreach (var source in StockLines(original))
        {
            var target = corrected.Lines.SingleOrDefault(l => l.CorrectionSourceLineNo == source.LineNo);
            var keepQuantity = Math.Min(target?.BaseQuantity ?? 0, source.BaseQuantity);
            // 在庫に戻した返品の行は、原価が戻した評価額のマイナス。評価額（プラス）にそろえて計算する。
            var isReturn = source.Behavior == LineBehavior.Return;
            var sourceValue = isReturn ? -(source.CostAmount ?? 0) : source.CostAmount ?? 0;
            var keepValue = keepQuantity == source.BaseQuantity
                ? sourceValue
                : Math.Round(sourceValue * keepQuantity / source.BaseQuantity, 0, MidpointRounding.AwayFromZero);
            var productId = source.ProductId!.Value;
            var reducedQuantity = source.BaseQuantity - keepQuantity;
            if (reducedQuantity > 0)
            {
                var reducedValue = sourceValue - keepValue;
                var request = new InventoryMovementRequest(
                    isReturn ? InventoryMovementKind.Shipment : InventoryMovementKind.ShipmentReturn, date, productId, warehouseId, red.SlipNumber, source.LineNo);
                operations.Add(isReturn
                    ? (productId, 1, source.LineNo, () => RemoveLineAsync(request, source, reducedQuantity, reducedValue, ct))
                    : (productId, 0, source.LineNo, () => ReceiveLineAsync(request, source, reducedQuantity, reducedValue, ct)));
            }

            if (target is null)
            {
                continue;
            }

            costs[target] = keepValue;
            var extra = target.BaseQuantity - keepQuantity;
            if (extra <= 0)
            {
                continue;
            }

            if (isReturn)
            {
                var extraValue = Math.Round(sourceValue * extra / source.BaseQuantity, 0, MidpointRounding.AwayFromZero);
                costs[target] += extraValue;
                var request = new InventoryMovementRequest(InventoryMovementKind.ShipmentReturn, date, productId, warehouseId, corrected.SlipNumber, target.LineNo);
                operations.Add((productId, 0, target.LineNo, () => ReceiveLineAsync(request, target, extra, extraValue, ct)));
            }
            else
            {
                var request = new InventoryMovementRequest(InventoryMovementKind.Shipment, date, productId, warehouseId, corrected.SlipNumber, target.LineNo);
                operations.Add((productId, 2, target.LineNo, async () => costs[target] += await IssueLineAsync(request, target, extra, ct)));
            }
        }

        foreach (var operation in operations.OrderBy(o => o.ProductId).ThenBy(o => o.Phase).ThenBy(o => o.LineNo))
        {
            await operation.Run();
        }

        foreach (var (target, value) in costs)
        {
            target.CostAmount = target.Behavior == LineBehavior.Return ? -value : value;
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

    /// <summary>1行ぶんの在庫を入庫する。失敗したときは、どの行の商品かが分かる文にして断る。</summary>
    /// <param name="request">受払の内容。</param>
    /// <param name="line">伝票の行。</param>
    /// <param name="quantity">入庫する数量（基準単位）。</param>
    /// <param name="amount">入庫する評価額。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task ReceiveLineAsync(InventoryMovementRequest request, SalesSlipLine line, decimal quantity, decimal amount, CancellationToken ct)
    {
        try
        {
            await ledger.ReceiveAsync(request, quantity, amount, ct);
        }
        catch (DomainException ex)
        {
            throw new DomainException($"{line.LineNo}行目「{line.ProductName}」：{ex.Message}");
        }
    }

    /// <summary>1行ぶんの在庫を、評価額を指定して引く（在庫に戻した返品の取消）。足りないときは、どの行の商品かが分かる文にして断る。</summary>
    /// <param name="request">受払の内容。</param>
    /// <param name="line">伝票の行。</param>
    /// <param name="quantity">引く数量（基準単位）。</param>
    /// <param name="amount">引く評価額。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task RemoveLineAsync(InventoryMovementRequest request, SalesSlipLine line, decimal quantity, decimal amount, CancellationToken ct)
    {
        try
        {
            await ledger.RemoveAsync(request, quantity, amount, ct);
        }
        catch (DomainException ex)
        {
            throw new DomainException($"{line.LineNo}行目「{line.ProductName}」：返品で戻した在庫を引けません。{ex.Message}");
        }
    }

    /// <summary>在庫を動かした行（原価のある行）を、商品・行番号の順に返す（在庫の行をロックする順番をそろえる）。</summary>
    /// <param name="slip">伝票。</param>
    /// <returns>在庫を動かした行。</returns>
    private static List<SalesSlipLine> StockLines(SalesSlip slip)
        => slip.Lines.Where(l => l.CostKind == SalesLineCostKind.StockIssue && l.ProductId != null && l.BaseQuantity > 0)
            .OrderBy(l => l.ProductId).ThenBy(l => l.LineNo).ToList();
}
