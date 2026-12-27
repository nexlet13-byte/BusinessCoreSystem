using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Inventory;

/// <summary>開始在庫の状態。値は DB に保存するので変更しない。</summary>
public enum InventoryOpeningStatus
{
    /// <summary>有効。</summary>
    Active = 1,

    /// <summary>取消済み。</summary>
    Cancelled = 2,
}

/// <summary>開始在庫の入力の1行（商品ごとの数量と評価額）。</summary>
/// <param name="ProductId">商品の Id。</param>
/// <param name="Quantity">数量（基準単位）。</param>
/// <param name="Amount">評価額（円）。</param>
public readonly record struct InventoryOpeningLineSpec(int ProductId, decimal Quantity, decimal Amount);

/// <summary>
/// 開始在庫。前のシステムから引き継ぐ在庫を、倉庫と基準日を決めて、複数の商品をまとめて1伝票で登録する。
/// 仕訳は、借方 商品／貸方 開始残高（評価額の合計）の1本。
/// </summary>
public class InventoryOpening : AuditableEntity
{
    /// <summary>明細の最大行数（CSV の取り込みの上限。画面の登録は <see cref="MaxFormLines"/> まで）。</summary>
    public const int MaxLines = 1000;

    /// <summary>画面で登録できる明細の行数（送信できる項目の数の上限に収まる範囲）。</summary>
    public const int MaxFormLines = 100;

    /// <summary>備考の最大文字数。</summary>
    public const int NoteMaxLength = 200;

    /// <summary>開始在庫番号。</summary>
    public string OpeningNumber { get; private set; } = string.Empty;

    /// <summary>倉庫の Id。</summary>
    public int WarehouseId { get; private set; }

    /// <summary>基準日（在庫を引き継ぐ日。仕訳の日付）。</summary>
    public DateOnly OpeningDate { get; private set; }

    /// <summary>備考。</summary>
    public string? Note { get; private set; }

    /// <summary>評価額の合計。</summary>
    public decimal TotalAmount { get; private set; }

    /// <summary>状態。</summary>
    public InventoryOpeningStatus Status { get; private set; } = InventoryOpeningStatus.Active;

    /// <summary>明細。</summary>
    public List<InventoryOpeningLine> Lines { get; private set; } = [];

    /// <summary>登録の仕訳。</summary>
    public JournalEntry? JournalEntry { get; private set; }

    /// <summary>登録の仕訳の Id。</summary>
    public int? JournalEntryId { get; private set; }

    /// <summary>取消の仕訳。</summary>
    public JournalEntry? CancelJournalEntry { get; private set; }

    /// <summary>取消の仕訳の Id。</summary>
    public int? CancelJournalEntryId { get; private set; }

    /// <summary>開始在庫を登録する。</summary>
    /// <param name="number">開始在庫番号。</param>
    /// <param name="warehouseId">倉庫の Id。</param>
    /// <param name="openingDate">基準日。</param>
    /// <param name="note">備考。</param>
    /// <param name="lines">明細（商品ごとの数量と評価額）。</param>
    /// <param name="createJournal">評価額の合計から仕訳を作る処理。</param>
    /// <returns>登録した開始在庫。</returns>
    /// <exception cref="DomainException">明細がない・多すぎる、商品が重なる、数量や評価額が正しくない、評価額の合計が0のとき。</exception>
    public static InventoryOpening Register(
        string number, int warehouseId, DateOnly openingDate, string? note,
        IReadOnlyList<InventoryOpeningLineSpec> lines, Func<decimal, JournalEntry> createJournal)
    {
        ArgumentException.ThrowIfNullOrEmpty(number);
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(createJournal);
        if (lines.Count is 0 or > MaxLines)
        {
            throw new DomainException($"開始在庫の明細は1〜{MaxLines}行で入力してください。");
        }

        if (lines.GroupBy(l => l.ProductId).Any(g => g.Count() > 1))
        {
            throw new DomainException("同じ商品が複数の行にあります。1つの行にまとめてください。");
        }

        var opening = new InventoryOpening
        {
            OpeningNumber = number, WarehouseId = warehouseId, OpeningDate = openingDate,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
        };
        var lineNo = 0;
        foreach (var line in lines)
        {
            lineNo++;
            if (!MovingAverage.IsValidQuantity(line.Quantity))
            {
                throw new DomainException($"{lineNo}行目：数量は0より大きく、小数{MovingAverage.QuantityDecimalPlaces}桁までで入力してください。");
            }

            if (!MovingAverage.IsValidAmount(line.Amount))
            {
                throw new DomainException($"{lineNo}行目：評価額は0以上の円単位で入力してください。");
            }

            opening.Lines.Add(new InventoryOpeningLine { LineNo = lineNo, ProductId = line.ProductId, Quantity = line.Quantity, Amount = line.Amount });
        }

        opening.TotalAmount = opening.Lines.Sum(l => l.Amount);
        if (opening.TotalAmount <= 0)
        {
            throw new DomainException("評価額の合計が0円の開始在庫は登録できません。");
        }

        opening.JournalEntry = createJournal(opening.TotalAmount);
        return opening;
    }

    /// <summary>開始在庫を取り消し、仕訳の赤仕訳を作る（在庫の戻しは呼び出し側で行う）。</summary>
    /// <param name="reverseJournal">赤仕訳を作る処理。</param>
    /// <exception cref="DomainException">取消済みのとき。</exception>
    public void Cancel(Func<JournalEntry, JournalEntry> reverseJournal)
    {
        ArgumentNullException.ThrowIfNull(reverseJournal);
        if (Status != InventoryOpeningStatus.Active)
        {
            throw new DomainException("この開始在庫は取り消し済みです。");
        }

        Status = InventoryOpeningStatus.Cancelled;
        CancelJournalEntry = reverseJournal(JournalEntry!);
    }
}

/// <summary>開始在庫の明細。</summary>
public class InventoryOpeningLine
{
    /// <summary>主キー。</summary>
    public int Id { get; set; }

    /// <summary>開始在庫の Id。</summary>
    public int InventoryOpeningId { get; set; }

    /// <summary>行番号。</summary>
    public int LineNo { get; set; }

    /// <summary>商品の Id。</summary>
    public int ProductId { get; set; }

    /// <summary>数量（基準単位）。</summary>
    public decimal Quantity { get; set; }

    /// <summary>評価額（円）。</summary>
    public decimal Amount { get; set; }
}
