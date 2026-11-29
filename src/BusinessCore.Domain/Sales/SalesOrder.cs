using System.ComponentModel.DataAnnotations;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Sales;

/// <summary>受注の状態。</summary>
public enum SalesOrderStatus
{
    [Display(Name = "受注")]
    Ordered = 1,

    [Display(Name = "一部出荷")]
    PartiallyShipped = 2,

    [Display(Name = "出荷済")]
    Shipped = 3,

    [Display(Name = "取消")]
    Cancelled = 9,
}

/// <summary>受注明細に指定する内容。商品名・単位・税区分は受注した時点の値を保存する。</summary>
public sealed record SalesOrderLineSpec(
    int ProductId, string ProductName, string Unit, decimal Quantity, decimal UnitPrice, TaxCategory TaxCategory);

/// <summary>
/// 受注。受注は簿記上の取引ではない（資産・負債が動かない）ので、仕訳は作らない。
/// 仕訳は出荷して売上を計上するときに作る。
/// </summary>
public class SalesOrder : AuditableEntity
{
    public const int MaxLines = 50;

    public string OrderNumber { get; set; } = string.Empty;

    public int CustomerId { get; private set; }

    public DateOnly OrderDate { get; private set; }

    public DateOnly? RequestedDeliveryDate { get; private set; }

    public string? Note { get; private set; }

    /// <summary>担当者（ログインユーザー名）。担当者印入りの帳票ではこの人の印を使う。</summary>
    public string? StaffUserName { get; set; }

    public SalesOrderStatus Status { get; private set; } = SalesOrderStatus.Ordered;

    public List<SalesOrderLine> Lines { get; private set; } = [];

    /// <summary>税抜の合計。消費税は請求書で税率ごとに計算するため、ここには持たない。</summary>
    public decimal AmountExcludingTax => Lines.Sum(l => l.Amount);

    /// <summary>出荷が始まる前だけ、内容の変更と取消ができる。</summary>
    public bool CanModify => Status == SalesOrderStatus.Ordered;

    /// <summary>受注内容を設定する（新規登録と変更で共通）。</summary>
    public void SetContents(
        int customerId,
        DateOnly orderDate,
        DateOnly? requestedDeliveryDate,
        string? note,
        IReadOnlyList<SalesOrderLineSpec> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        EnsureModifiable("変更");

        if (lines.Count == 0)
        {
            throw new DomainException("明細を1行以上入力してください。");
        }

        if (lines.Count > MaxLines)
        {
            throw new DomainException($"明細は{MaxLines}行までです。");
        }

        if (requestedDeliveryDate < orderDate)
        {
            throw new DomainException("希望納期は受注日以降の日付にしてください。");
        }

        for (var i = 0; i < lines.Count; i++)
        {
            Validate(lines[i], i + 1);
        }

        CustomerId = customerId;
        OrderDate = orderDate;
        RequestedDeliveryDate = requestedDeliveryDate;
        Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();

        // 既存の明細は行番号ごとに上書きし、増減分だけ追加・削除する。
        for (var i = 0; i < lines.Count; i++)
        {
            if (i == Lines.Count)
            {
                Lines.Add(new SalesOrderLine { LineNo = i + 1 });
            }

            Lines[i].Apply(lines[i]);
        }

        Lines.RemoveRange(lines.Count, Lines.Count - lines.Count);
    }

    public void Cancel()
    {
        EnsureModifiable("取消");
        Status = SalesOrderStatus.Cancelled;
    }

    /// <summary>出荷した数量を記録して、受注の状態を進める。受注残を超える出荷はできない。</summary>
    public void RecordShipment(int lineNo, decimal quantity)
    {
        if (Status is SalesOrderStatus.Cancelled or SalesOrderStatus.Shipped)
        {
            throw new DomainException("取消または出荷済の受注は出荷できません。");
        }

        var line = Lines.SingleOrDefault(l => l.LineNo == lineNo)
            ?? throw new DomainException($"受注に {lineNo} 行目はありません。");

        if (quantity <= 0)
        {
            throw new DomainException("出荷数量は0より大きい値にしてください。");
        }

        if (quantity > line.RemainingQuantity)
        {
            throw new DomainException($"{lineNo}行目の出荷数量が受注残（{line.RemainingQuantity:#,##0.##}）を超えています。");
        }

        line.ShippedQuantity += quantity;
        Status = Lines.All(l => l.RemainingQuantity == 0) ? SalesOrderStatus.Shipped : SalesOrderStatus.PartiallyShipped;
    }

    private static void Validate(SalesOrderLineSpec line, int lineNo)
    {
        if (line.Quantity <= 0)
        {
            throw new DomainException($"{lineNo}行目：数量は0より大きい値にしてください。");
        }

        if (line.UnitPrice < 0)
        {
            throw new DomainException($"{lineNo}行目：単価は0以上にしてください。");
        }

        if (decimal.Round(line.Quantity, 2) != line.Quantity || decimal.Round(line.UnitPrice, 2) != line.UnitPrice)
        {
            throw new DomainException($"{lineNo}行目：数量と単価は小数第2位までで入力してください。");
        }
    }

    private void EnsureModifiable(string operation)
    {
        if (!CanModify)
        {
            throw new DomainException($"出荷が始まった受注や取り消した受注は{operation}できません。");
        }
    }
}
