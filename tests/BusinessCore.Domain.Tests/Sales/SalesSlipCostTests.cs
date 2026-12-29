using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Tests.Sales;

/// <summary>売上伝票の原価（在庫の払出原価）と、売上原価の仕訳・出荷元の倉庫の扱い。</summary>
public class SalesSlipCostTests
{
    private static readonly DateOnly Day = new(2027, 1, 10);

    private static JournalEntry SalesJournal(SalesSlip slip)
        => JournalEntry.Create(JournalSourceType.Sales, "JE1", Day, "売上",
            [
                JournalLine.OfDebit(1, slip.AmountIncludingTax),
                JournalLine.OfCredit(2, slip.AmountExcludingTax),
                JournalLine.OfCredit(3, slip.TaxAmount),
            ]);

    private static JournalEntry CostJournal(decimal amount)
        => JournalEntry.Create(JournalSourceType.SalesCost, "JC1", Day, "売上原価", [JournalLine.OfDebit(4, amount), JournalLine.OfCredit(5, amount)]);

    /// <summary>10個×100円を出荷して計上し、1行目に原価420円（在庫の払出）を付ける。</summary>
    private static SalesSlip PostedWithCost(int warehouseId = 7)
    {
        var order = new SalesOrder();
        order.SetContents(1, Day, null, null, [new SalesOrderLineSpec(1, "商品", "個", 10, 100, TaxCategory.Standard)]);
        var slip = SalesSlip.Ship("SL1", order, new Dictionary<int, decimal> { [1] = 4 }, Day, RevenueRecognitionBasis.Shipment, 1);
        slip.SetWarehouse(warehouseId);
        slip.Lines[0].CostAmount = 420;
        slip.Lines[0].CostKind = SalesLineCostKind.StockIssue;
        slip.Post(Day, SalesJournal);
        return slip;
    }

    [Fact]
    public void 払出原価の合計は_払出の行の原価だけを足す()
    {
        var slip = PostedWithCost();
        slip.Lines.Add(new SalesSlipLine { LineNo = 2, CostAmount = 999, CostKind = null });

        Assert.Equal(420m, slip.StockCostAmount);
    }

    [Fact]
    public void サンプルの行の原価は_見本品費の分として分け_返品を戻した行の原価はマイナスのまま合計に入る()
    {
        var slip = PostedWithCost();
        slip.Lines.Add(new SalesSlipLine { LineNo = 2, Behavior = LineBehavior.Sample, CostAmount = 105, CostKind = SalesLineCostKind.StockIssue });
        slip.Lines.Add(new SalesSlipLine { LineNo = 3, Behavior = LineBehavior.Return, CostAmount = -210, CostKind = SalesLineCostKind.StockIssue });

        Assert.Equal(105m, slip.SampleCostAmount);
        Assert.Equal(315m, slip.StockCostAmount);
    }

    [Fact]
    public void 受注の出荷元の倉庫は_任意で決めて_あとから空にもできる()
    {
        var order = new SalesOrder();
        order.SetContents(1, Day, null, null, [new SalesOrderLineSpec(1, "商品", "個", 10, 100, TaxCategory.Standard)]);

        order.SetWarehouse(3);
        Assert.Equal(3, order.WarehouseId);
        order.SetWarehouse(null);
        Assert.Null(order.WarehouseId);
    }

    [Fact]
    public void 売上原価の仕訳は_計上済みの伝票に1回だけ付けられる()
    {
        var slip = PostedWithCost();

        slip.AttachCostJournal(CostJournal(420));

        Assert.NotNull(slip.CostJournalEntry);
        Assert.Throws<DomainException>(() => slip.AttachCostJournal(CostJournal(420)));
    }

    [Fact]
    public void 計上前の伝票には_売上原価の仕訳を付けられない()
    {
        var order = new SalesOrder();
        order.SetContents(1, Day, null, null, [new SalesOrderLineSpec(1, "商品", "個", 10, 100, TaxCategory.Standard)]);
        var slip = SalesSlip.Ship("SL1", order, new Dictionary<int, decimal> { [1] = 4 }, Day, RevenueRecognitionBasis.Acceptance, 1);

        Assert.Throws<DomainException>(() => slip.AttachCostJournal(CostJournal(420)));
    }

    [Fact]
    public void 赤伝は原価の符号を反転し_倉庫は元の伝票と同じ()
    {
        var order = new SalesOrder();
        order.SetContents(1, Day, null, null, [new SalesOrderLineSpec(1, "商品", "個", 10, 100, TaxCategory.Standard)]);
        var slip = SalesSlip.Ship("SL1", order, new Dictionary<int, decimal> { [1] = 4 }, Day, RevenueRecognitionBasis.Shipment, 1);
        slip.SetWarehouse(7);
        slip.Lines[0].CostAmount = 420;
        slip.Lines[0].CostKind = SalesLineCostKind.StockIssue;
        slip.Post(Day, SalesJournal);
        slip.AttachCostJournal(CostJournal(420));

        var red = slip.Reverse("SL2", Day, order, j => j.Reverse("JE2", Day, "取消"));

        Assert.Equal((-420m, SalesLineCostKind.StockIssue), (red.Lines[0].CostAmount, red.Lines[0].CostKind));
        Assert.Equal(-420m, red.StockCostAmount);
        Assert.Equal(7, red.WarehouseId);
        // 元の伝票の原価と売上原価の仕訳は変わらない。
        Assert.Equal(420m, slip.StockCostAmount);
        Assert.NotNull(slip.CostJournalEntry);
        red.AttachCostJournal(CostJournal(420).Reverse("JC2", Day, "取消"));
        Assert.Equal(-420m, red.CostJournalEntry!.TotalDebit);
    }

    [Fact]
    public void 訂正後の伝票は倉庫を引き継ぎ_原価は引き継がない()
    {
        var order = new SalesOrder();
        order.SetContents(1, Day, null, null, [new SalesOrderLineSpec(1, "商品", "個", 10, 100, TaxCategory.Standard)]);
        var slip = SalesSlip.Ship("SL1", order, new Dictionary<int, decimal> { [1] = 4 }, Day, RevenueRecognitionBasis.Shipment, 1);
        slip.SetWarehouse(7);
        slip.Lines[0].CostAmount = 420;
        slip.Lines[0].CostKind = SalesLineCostKind.StockIssue;
        slip.Post(Day, SalesJournal);

        var (_, corrected) = slip.Correct("SL2", "SL3", [new SlipLineCorrection(1, 3, 100)], order, j => j.Reverse("JE2", Day, "訂正"), SalesJournal);

        Assert.Equal(7, corrected.WarehouseId);
        // 原価は、在庫を動かす処理（アプリケーション）が決める。ここでは空のまま。
        Assert.Null(corrected.Lines[0].CostAmount);
        Assert.Equal(0m, corrected.StockCostAmount);
    }
}
