using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Inventory;

namespace BusinessCore.Domain.Tests.Inventory;

/// <summary>開始在庫の登録・取消。</summary>
public class InventoryOpeningTests
{
    private static readonly DateOnly Day = new(2027, 4, 1);

    private static JournalEntry Journal(decimal total)
        => JournalEntry.Create(JournalSourceType.InventoryOpening, "JE00000001", Day, "開始在庫", [JournalLine.OfDebit(1, total), JournalLine.OfCredit(2, total)]);

    private static InventoryOpening Register(params InventoryOpeningLineSpec[] lines)
        => InventoryOpening.Register("IO00000001", 7, Day, " 備考 ", lines, Journal);

    [Fact]
    public void 登録すると明細に行番号が付き_評価額の合計で仕訳を作る()
    {
        var opening = Register(new InventoryOpeningLineSpec(10, 5, 500), new InventoryOpeningLineSpec(11, 2.5m, 1200));

        Assert.Equal(1700m, opening.TotalAmount);
        Assert.Equal([1, 2], opening.Lines.Select(l => l.LineNo));
        Assert.Equal(1700m, opening.JournalEntry!.TotalDebit);
        Assert.Equal("備考", opening.Note);
        Assert.Equal(InventoryOpeningStatus.Active, opening.Status);
    }

    [Fact]
    public void 明細がないか多すぎると断る()
    {
        Assert.Throws<DomainException>(() => Register());
        var many = Enumerable.Range(1, InventoryOpening.MaxLines + 1).Select(i => new InventoryOpeningLineSpec(i, 1, 1)).ToArray();
        Assert.Throws<DomainException>(() => Register(many));
        Register(many.Take(InventoryOpening.MaxLines).ToArray());
    }

    [Fact]
    public void 同じ商品が2行あると断る()
        => Assert.Throws<DomainException>(() => Register(new InventoryOpeningLineSpec(10, 1, 100), new InventoryOpeningLineSpec(10, 2, 200)));

    [Theory]
    [InlineData(0, 100)]
    [InlineData(-1, 100)]
    [InlineData(1.000001, 100)]
    [InlineData(1, -1)]
    [InlineData(1, 100.5)]
    public void 数量と評価額の誤りは行番号つきで断る(double quantity, double amount)
    {
        var ex = Assert.Throws<DomainException>(() => Register(new InventoryOpeningLineSpec(10, 1, 100), new InventoryOpeningLineSpec(11, (decimal)quantity, (decimal)amount)));
        Assert.Contains("2行目", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 評価額の合計が0円だと断る()
        => Assert.Throws<DomainException>(() => Register(new InventoryOpeningLineSpec(10, 1, 0)));

    [Fact]
    public void 評価額が0円の行があっても_合計が0より大きければ登録できる()
        => Assert.Equal(100m, Register(new InventoryOpeningLineSpec(10, 1, 0), new InventoryOpeningLineSpec(11, 1, 100)).TotalAmount);

    [Fact]
    public void 取り消すと状態が変わり赤仕訳ができ_二重の取消は断る()
    {
        var opening = Register(new InventoryOpeningLineSpec(10, 1, 100));

        opening.Cancel(j => j.Reverse("JE00000002", Day, "取消"));

        Assert.Equal(InventoryOpeningStatus.Cancelled, opening.Status);
        Assert.Equal(-100m, opening.CancelJournalEntry!.TotalDebit);
        Assert.Throws<DomainException>(() => opening.Cancel(j => j.Reverse("JE00000003", Day, "取消")));
    }
}
