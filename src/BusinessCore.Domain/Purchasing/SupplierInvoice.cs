using System.ComponentModel.DataAnnotations;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Purchasing;

/// <summary>仕入先の請求書（仕入）の状態。値は DB に保存するので変更しない。</summary>
public enum SupplierInvoiceStatus
{
    /// <summary>確定。入荷と突き合わせて、仕入を確定した。</summary>
    [Display(Name = "確定")]
    Confirmed = 1,

    /// <summary>取り消した（入荷は未仕入に戻し、仕訳は赤仕訳で戻した）。</summary>
    [Display(Name = "取消")]
    Cancelled = 9,
}

/// <summary>請求書の、入荷の明細に結びつく行の入力。</summary>
/// <param name="ReceivingLineId">入荷の明細の Id。</param>
/// <param name="Quantity">請求数量（入荷した単位）。</param>
/// <param name="UnitPrice">請求書の単価（税抜。入荷した単位あたり）。</param>
/// <param name="Amount">請求書の金額（税抜）。空なら数量×単価を端数処理した額。</param>
public readonly record struct InvoiceReceivingLineSpec(int ReceivingLineId, decimal Quantity, decimal UnitPrice, decimal? Amount);

/// <summary>請求書の、仕入返品の明細に結びつく行の入力（仕入先の赤伝）。数量と金額はプラスで入れ、請求書ではマイナスになる。</summary>
/// <param name="PurchaseReturnLineId">仕入返品の明細の Id。</param>
/// <param name="Quantity">返品の数量（返品した単位）。</param>
/// <param name="UnitPrice">赤伝の単価（税抜。返品した単位あたり）。</param>
/// <param name="Amount">赤伝の金額（税抜。プラスで入れる）。空なら数量×単価を端数処理した額。</param>
public readonly record struct InvoiceReturnLineSpec(int PurchaseReturnLineId, decimal Quantity, decimal UnitPrice, decimal? Amount);

/// <summary>請求書の、入荷に結びつかない行（送料・経費・値引き・割戻しなど）の入力。</summary>
/// <param name="AccountId">費用などの勘定科目の Id。</param>
/// <param name="Description">摘要。</param>
/// <param name="TaxCategory">税区分。</param>
/// <param name="Amount">金額（税抜。値引き・割戻しはマイナス）。</param>
public readonly record struct InvoiceFreeLineSpec(int AccountId, string Description, TaxCategory TaxCategory, decimal Amount);

/// <summary>
/// 仕入先の請求書。入荷と突き合わせて仕入を確定する（登録と確定は同じ操作）。
/// 買掛金は請求額になる。確定で、請求額と入荷の暫定額の差（単価の差＝仕入価格差異、消費税の差）を仕訳にする。
/// 在庫の評価額（単価）は、あとから直さない。
/// </summary>
public class SupplierInvoice : AuditableEntity
{
    /// <summary>明細の最大行数。</summary>
    public const int MaxLines = 100;

    /// <summary>備考の最大文字数。</summary>
    public const int NoteMaxLength = 200;

    /// <summary>仕入先の請求書番号の最大文字数。</summary>
    public const int SupplierNumberMaxLength = 30;

    /// <summary>摘要の最大文字数。</summary>
    public const int DescriptionMaxLength = 100;

    /// <summary>社内の番号。</summary>
    public string InvoiceNumber { get; private set; } = string.Empty;

    /// <summary>仕入先の Id。</summary>
    public int SupplierId { get; private set; }

    /// <summary>仕入先が付けた請求書の番号。</summary>
    public string SupplierInvoiceNumber { get; private set; } = string.Empty;

    /// <summary>請求日（確定の仕訳の日付）。</summary>
    public DateOnly InvoiceDate { get; private set; }

    /// <summary>支払期日。</summary>
    public DateOnly DueDate { get; private set; }

    /// <summary>備考。</summary>
    public string? Note { get; private set; }

    /// <summary>確定した時点の消費税の端数処理。</summary>
    public RoundingMode TaxRounding { get; private set; } = TradeSettings.Default.TaxRounding;

    /// <summary>確定した時点の金額の端数処理。</summary>
    public RoundingMode AmountRounding { get; private set; } = TradeSettings.Default.AmountRounding;

    /// <summary>状態。</summary>
    public SupplierInvoiceStatus Status { get; private set; } = SupplierInvoiceStatus.Confirmed;

    /// <summary>突き合わせた入荷の暫定の消費税の合計（確定の仕訳で、請求書の消費税との差を調整する）。</summary>
    public decimal ProvisionalTaxAmount { get; private set; }

    /// <summary>明細。</summary>
    public List<SupplierInvoiceLine> Lines { get; private set; } = [];

    /// <summary>税率ごとの金額と消費税。</summary>
    public List<SupplierInvoiceTax> Taxes { get; private set; } = [];

    /// <summary>確定の仕訳（請求額と暫定額に差がないときは null）。</summary>
    public JournalEntry? JournalEntry { get; private set; }

    /// <summary>確定の仕訳の Id。</summary>
    public int? JournalEntryId { get; private set; }

    /// <summary>取消の仕訳。</summary>
    public JournalEntry? CancelJournalEntry { get; private set; }

    /// <summary>取消の仕訳の Id。</summary>
    public int? CancelJournalEntryId { get; private set; }

    /// <summary>税抜の合計。</summary>
    public decimal AmountExcludingTax => Lines.Sum(l => l.Amount);

    /// <summary>消費税の合計。</summary>
    public decimal TaxAmount => Taxes.Sum(t => t.TaxAmount);

    /// <summary>請求額（税込。買掛金になる額）。</summary>
    public decimal AmountIncludingTax => AmountExcludingTax + TaxAmount;

    /// <summary>入荷・返品の暫定の税抜額の合計（結びつけた行。返品はマイナス）。</summary>
    public decimal ProvisionalAmount => Lines.Where(l => l.IsLinked).Sum(l => l.ProvisionalAmount);

    /// <summary>仕入価格差異（結びつけた行の、請求額と暫定額の差。請求が高いとプラス）。</summary>
    public decimal PriceVariance => Lines.Where(l => l.IsLinked).Sum(l => l.Amount - l.ProvisionalAmount);

    /// <summary>消費税の差（請求書の消費税 － 入荷の暫定の消費税。請求が高いとプラス）。</summary>
    public decimal TaxVariance => TaxAmount - ProvisionalTaxAmount;

    /// <summary>買掛金に足す額（請求額 － 入荷の暫定の税込額）。入荷のときに買掛金へ入れた額との差。</summary>
    public decimal PayableAdjustment => AmountIncludingTax - ProvisionalAmount - ProvisionalTaxAmount;

    /// <summary>
    /// 請求書を登録して、仕入を確定する。入荷は、明細をすべて請求書に載せる（入荷の一部だけは確定できない）。
    /// 数量は、商品ごとに、基準単位の合計で入荷の合格数量と比べる。
    /// </summary>
    /// <param name="number">社内の番号。</param>
    /// <param name="supplierId">仕入先の Id。</param>
    /// <param name="supplierInvoiceNumber">仕入先の請求書番号。</param>
    /// <param name="invoiceDate">請求日。</param>
    /// <param name="dueDate">支払期日。</param>
    /// <param name="note">備考。</param>
    /// <param name="settings">消費税と金額の端数処理の設定。</param>
    /// <param name="receivings">突き合わせる入荷（明細を含む）。</param>
    /// <param name="returns">突き合わせる仕入返品（明細を含む）。</param>
    /// <param name="linked">入荷の明細に結びつく行。</param>
    /// <param name="returnLines">仕入返品の明細に結びつく行（仕入先の赤伝）。</param>
    /// <param name="free">入荷に結びつかない行。</param>
    /// <param name="enteredTax">請求書に書かれた、税区分ごとの消費税額（空欄の税区分は自社の計算）。</param>
    /// <param name="createJournal">確定の仕訳を作る処理（差がなければ null を返す）。</param>
    /// <returns>確定した請求書。</returns>
    /// <exception cref="DomainException">入荷・明細・数量・消費税・日付が正しくないとき。</exception>
    public static SupplierInvoice Register(
        string number, int supplierId, string supplierInvoiceNumber, DateOnly invoiceDate, DateOnly dueDate, string? note,
        TradeSettings settings, IReadOnlyList<Receiving> receivings, IReadOnlyList<PurchaseReturn> returns, IReadOnlyList<InvoiceReceivingLineSpec> linked,
        IReadOnlyList<InvoiceReturnLineSpec> returnLines, IReadOnlyList<InvoiceFreeLineSpec> free, IReadOnlyDictionary<TaxCategory, decimal> enteredTax,
        Func<SupplierInvoice, JournalEntry?> createJournal)
    {
        ArgumentException.ThrowIfNullOrEmpty(number);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(receivings);
        ArgumentNullException.ThrowIfNull(returns);
        ArgumentNullException.ThrowIfNull(linked);
        ArgumentNullException.ThrowIfNull(returnLines);
        ArgumentNullException.ThrowIfNull(free);
        ArgumentNullException.ThrowIfNull(enteredTax);
        ArgumentNullException.ThrowIfNull(createJournal);

        var supplierNumber = supplierInvoiceNumber?.Trim() ?? string.Empty;
        if (supplierNumber.Length is 0 or > SupplierNumberMaxLength)
        {
            throw new DomainException($"仕入先の請求書番号は、1〜{SupplierNumberMaxLength}文字で入力してください。");
        }

        if (dueDate < invoiceDate)
        {
            throw new DomainException("支払期日は、請求日以降にしてください。");
        }

        if (linked.Count + returnLines.Count + free.Count == 0)
        {
            throw new DomainException("明細を1行以上入力してください。");
        }

        if (linked.Count + returnLines.Count + free.Count > MaxLines)
        {
            throw new DomainException($"明細は{MaxLines}行までです。");
        }

        CheckReceivings(supplierId, invoiceDate, receivings, linked);
        CheckReturns(supplierId, invoiceDate, returns, returnLines);
        var lines = new List<SupplierInvoiceLine>();
        var lineByReceivingLine = receivings.SelectMany(r => r.Lines.Select(l => (Receiving: r, Line: l))).ToDictionary(x => x.Line.Id);
        foreach (var spec in linked)
        {
            var (receiving, source) = lineByReceivingLine[spec.ReceivingLineId];
            var no = lines.Count + 1;
            if (spec.Quantity <= 0 || decimal.Round(spec.Quantity, 2) != spec.Quantity)
            {
                throw new DomainException($"{no}行目：請求数量は0より大きい、小数第2位までの値にしてください。");
            }

            if (spec.UnitPrice < 0 || decimal.Round(spec.UnitPrice, ProductUnit.PurchasePriceDecimalPlaces) != spec.UnitPrice)
            {
                throw new DomainException($"{no}行目：単価は0以上の、小数第{ProductUnit.PurchasePriceDecimalPlaces}位までの値にしてください。");
            }

            if (spec.Amount is { } entered && (entered < 0 || entered != decimal.Truncate(entered)))
            {
                throw new DomainException($"{no}行目：金額は0以上の円単位で入力してください。");
            }

            lines.Add(new SupplierInvoiceLine
            {
                LineNo = no, ReceivingLineId = source.Id, ProductId = source.ProductId, Description = source.ProductName,
                Unit = source.Unit, ConversionQuantity = source.ConversionQuantity, Quantity = spec.Quantity, UnitPrice = spec.UnitPrice,
                TaxCategory = source.TaxCategory, ProvisionalAmount = source.Amount,
                Amount = spec.Amount ?? Rounding.ToYen(spec.Quantity * spec.UnitPrice, settings.AmountRounding),
                // 税は、入荷日の税率で計算する（入荷の暫定と同じ）。
                TaxDate = receiving.ReceivingDate,
            });
        }


        var returnLineById = returns.SelectMany(r => r.Lines.Select(l => (Return: r, Line: l))).ToDictionary(x => x.Line.Id);
        foreach (var spec in returnLines)
        {
            var (purchaseReturn, source) = returnLineById[spec.PurchaseReturnLineId];
            var no = lines.Count + 1;
            if (spec.Quantity <= 0 || decimal.Round(spec.Quantity, 2) != spec.Quantity)
            {
                throw new DomainException($"{no}行目：返品の数量は0より大きい、小数第2位までの値にしてください。");
            }

            if (spec.UnitPrice < 0 || decimal.Round(spec.UnitPrice, ProductUnit.PurchasePriceDecimalPlaces) != spec.UnitPrice)
            {
                throw new DomainException($"{no}行目：単価は0以上の、小数第{ProductUnit.PurchasePriceDecimalPlaces}位までの値にしてください。");
            }

            if (spec.Amount is { } entered && (entered < 0 || entered != decimal.Truncate(entered)))
            {
                throw new DomainException($"{no}行目：金額は0以上の円単位で入力してください（返品の金額はプラスで入れます）。");
            }

            // 返品の行は、数量・金額・暫定の金額をマイナスで持つ（買掛金を減らす側）。
            lines.Add(new SupplierInvoiceLine
            {
                LineNo = no, PurchaseReturnLineId = source.Id, ProductId = source.ProductId, Description = source.ProductName,
                Unit = source.Unit, ConversionQuantity = source.ConversionQuantity, Quantity = -spec.Quantity, UnitPrice = spec.UnitPrice,
                TaxCategory = source.TaxCategory, ProvisionalAmount = -source.Amount,
                Amount = -(spec.Amount ?? Rounding.ToYen(spec.Quantity * spec.UnitPrice, settings.AmountRounding)),
                TaxDate = purchaseReturn.ReturnDate,
            });
        }

        CheckQuantities(receivings, returns, lines);
        foreach (var spec in free)

        {
            var no = lines.Count + 1;
            var description = spec.Description?.Trim() ?? string.Empty;
            if (description.Length is 0 or > DescriptionMaxLength)
            {
                throw new DomainException($"{no}行目：摘要は1〜{DescriptionMaxLength}文字で入力してください。");
            }

            if (spec.Amount == 0 || spec.Amount != decimal.Truncate(spec.Amount) || !TaxCategoryRules.ForProduct.Contains(spec.TaxCategory))
            {
                throw new DomainException($"{no}行目：金額は0以外の円単位で、仕入に使える税区分を選んでください。");
            }

            lines.Add(new SupplierInvoiceLine
            {
                LineNo = no, AccountId = spec.AccountId, Description = description, TaxCategory = spec.TaxCategory, Amount = spec.Amount,
                TaxDate = invoiceDate,
            });
        }

        var invoice = new SupplierInvoice
        {
            InvoiceNumber = number, SupplierId = supplierId, SupplierInvoiceNumber = supplierNumber, InvoiceDate = invoiceDate, DueDate = dueDate,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
            TaxRounding = settings.TaxRounding, AmountRounding = settings.AmountRounding, Lines = lines,
            ProvisionalTaxAmount = receivings.Sum(r => r.CalculateTax().Sum(t => t.TaxAmount)) - returns.Sum(r => r.CalculateTax().Sum(t => t.TaxAmount)),
        };

        var taxLines = SalesTax.Calculate(
            lines.Select(l => new TaxableLine(l.Amount, TaxRateTable.Get(l.TaxCategory, l.TaxDate))), settings, enteredTax);
        if (taxLines.Select(t => t.Error).FirstOrDefault(e => e is not null) is { } error)
        {
            throw new DomainException(error);
        }

        invoice.Taxes = taxLines.Select(t => new SupplierInvoiceTax
        {
            TaxCategory = t.TaxRate.Category, TaxRate = t.TaxRate.Rate, AmountExcludingTax = t.AmountExcludingTax,
            TaxAmount = t.TaxAmount, CalculatedTaxAmount = t.CalculatedTax, IsEntered = t.EnteredTax is not null,
        }).ToList();

        foreach (var receiving in receivings)
        {
            receiving.AttachInvoice(invoice);
        }

        foreach (var purchaseReturn in returns)
        {
            purchaseReturn.AttachInvoice(invoice);
        }

        invoice.JournalEntry = createJournal(invoice);
        return invoice;
    }

    /// <summary>請求書を取り消し、入荷を未仕入に戻して、仕訳の赤仕訳を作る。</summary>
    /// <param name="receivings">この請求書で確定した入荷。</param>
    /// <param name="returns">この請求書で確定した仕入返品。</param>
    /// <param name="reverseJournal">赤仕訳を作る処理。</param>
    /// <exception cref="DomainException">取消済みのとき。</exception>
    public void Cancel(IEnumerable<Receiving> receivings, IEnumerable<PurchaseReturn> returns, Func<JournalEntry, JournalEntry> reverseJournal)
    {
        ArgumentNullException.ThrowIfNull(receivings);
        ArgumentNullException.ThrowIfNull(returns);
        ArgumentNullException.ThrowIfNull(reverseJournal);
        if (Status != SupplierInvoiceStatus.Confirmed)
        {
            throw new DomainException("この請求書は取り消し済みです。");
        }

        Status = SupplierInvoiceStatus.Cancelled;
        foreach (var receiving in receivings)
        {
            receiving.DetachInvoice();
        }

        foreach (var purchaseReturn in returns)
        {
            purchaseReturn.DetachInvoice();
        }

        CancelJournalEntry = JournalEntry is null ? null : reverseJournal(JournalEntry);
    }

    /// <summary>突き合わせる入荷を確かめる。同じ仕入先の、未仕入の入荷で、入荷の明細がすべて請求書に載っていること。</summary>
    /// <param name="supplierId">仕入先の Id。</param>
    /// <param name="invoiceDate">請求日。</param>
    /// <param name="receivings">入荷。</param>
    /// <param name="linked">入荷の明細に結びつく行。</param>
    private static void CheckReceivings(
        int supplierId, DateOnly invoiceDate, IReadOnlyList<Receiving> receivings, IReadOnlyList<InvoiceReceivingLineSpec> linked)
    {
        foreach (var receiving in receivings)
        {
            if (receiving.SupplierId != supplierId)
            {
                throw new DomainException($"入荷 {receiving.ReceivingNumber} は、別の仕入先の入荷です。");
            }

            if (receiving.Status != ReceivingStatus.Received || receiving.SupplierInvoiceId != null || receiving.SupplierInvoice != null)
            {
                throw new DomainException($"入荷 {receiving.ReceivingNumber} は、取り消し済みか、すでに仕入を確定しています。");
            }

            if (invoiceDate < receiving.ReceivingDate)
            {
                throw new DomainException($"請求日は、入荷 {receiving.ReceivingNumber} の入荷日（{receiving.ReceivingDate:yyyy/MM/dd}）以降にしてください。");
            }

            var ids = receiving.Lines.Where(l => l.AcceptedQuantity > 0).Select(l => l.Id).ToHashSet();
            var picked = linked.Where(s => ids.Contains(s.ReceivingLineId)).Select(s => s.ReceivingLineId).ToList();
            if (picked.Count != ids.Count || picked.Distinct().Count() != ids.Count)
            {
                throw new DomainException($"入荷 {receiving.ReceivingNumber} は、明細（合格した数量のあるもの）をすべて請求書に載せてください（一部だけは確定できません）。");
            }
        }

        var all = receivings.SelectMany(r => r.Lines).Select(l => l.Id).ToHashSet();
        if (linked.Any(s => !all.Contains(s.ReceivingLineId)))
        {
            throw new DomainException("請求書の明細が、選んだ入荷の明細と合っていません。画面を開き直してください。");
        }
    }

    /// <summary>突き合わせる仕入返品を確かめる。同じ仕入先の、未仕入の返品で、明細がすべて請求書に載っていること。</summary>
    /// <param name="supplierId">仕入先の Id。</param>
    /// <param name="invoiceDate">請求日。</param>
    /// <param name="returns">仕入返品。</param>
    /// <param name="returnLines">仕入返品の明細に結びつく行。</param>
    private static void CheckReturns(
        int supplierId, DateOnly invoiceDate, IReadOnlyList<PurchaseReturn> returns, IReadOnlyList<InvoiceReturnLineSpec> returnLines)
    {
        foreach (var purchaseReturn in returns)
        {
            if (purchaseReturn.SupplierId != supplierId)
            {
                throw new DomainException($"返品 {purchaseReturn.ReturnNumber} は、別の仕入先の返品です。");
            }

            if (purchaseReturn.Status != PurchaseReturnStatus.Returned || purchaseReturn.SupplierInvoiceId != null || purchaseReturn.SupplierInvoice != null)
            {
                throw new DomainException($"返品 {purchaseReturn.ReturnNumber} は、取り消し済みか、すでに仕入を確定しています。");
            }

            if (invoiceDate < purchaseReturn.ReturnDate)
            {
                throw new DomainException($"請求日は、返品 {purchaseReturn.ReturnNumber} の返品日（{purchaseReturn.ReturnDate:yyyy/MM/dd}）以降にしてください。");
            }

            var ids = purchaseReturn.Lines.Select(l => l.Id).ToHashSet();
            var picked = returnLines.Where(s => ids.Contains(s.PurchaseReturnLineId)).Select(s => s.PurchaseReturnLineId).ToList();
            if (picked.Count != ids.Count || picked.Distinct().Count() != ids.Count)
            {
                throw new DomainException($"返品 {purchaseReturn.ReturnNumber} は、明細をすべて請求書に載せてください（一部だけは確定できません）。");
            }
        }

        var all = returns.SelectMany(r => r.Lines).Select(l => l.Id).ToHashSet();
        if (returnLines.Any(s => !all.Contains(s.PurchaseReturnLineId)))
        {
            throw new DomainException("請求書の明細が、選んだ返品の明細と合っていません。画面を開き直してください。");
        }
    }

    /// <summary>請求数量の合計（返品はマイナス）が、入荷の合格数量の合計から返品を引いた数量と、商品ごとに（基準単位で）一致するかを確かめる。</summary>
    /// <param name="receivings">入荷。</param>
    /// <param name="returns">仕入返品。</param>
    /// <param name="lines">請求書の、入荷に結びつく行。</param>
    private static void CheckQuantities(IReadOnlyList<Receiving> receivings, IReadOnlyList<PurchaseReturn> returns, List<SupplierInvoiceLine> lines)
    {
        var accepted = receivings.SelectMany(r => r.Lines).Select(l => (l.ProductId, Quantity: l.BaseAcceptedQuantity))
            .Concat(returns.SelectMany(r => r.Lines).Select(l => (l.ProductId, Quantity: -l.BaseQuantity)))
            .GroupBy(x => x.ProductId).ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));
        var invoiced = lines.Where(l => l.ProductId != null).GroupBy(l => l.ProductId!.Value).ToDictionary(g => g.Key, g => g.Sum(l => l.BaseQuantity));
        foreach (var (productId, quantity) in accepted)
        {
            if (invoiced.GetValueOrDefault(productId) != quantity)
            {
                var name = lines.First(l => l.ProductId == productId).Description;
                throw new DomainException(
                    $"「{name}」の請求数量の合計（基準単位 {invoiced.GetValueOrDefault(productId):#,0.#####}）が、入荷の合格数量から返品を引いた数量（{quantity:#,0.#####}）と一致しません。先に入荷（不合格）や返品を直してください。");
            }
        }
    }
}

/// <summary>請求書の明細。入荷の明細に結びつく行と、結びつかない行（勘定科目で入れる）がある。</summary>
public class SupplierInvoiceLine
{
    /// <summary>主キー。</summary>
    public int Id { get; set; }

    /// <summary>請求書の Id。</summary>
    public int SupplierInvoiceId { get; set; }

    /// <summary>行番号。</summary>
    public int LineNo { get; set; }

    /// <summary>結びつけた入荷の明細の Id（結びつかない行は null）。</summary>
    public int? ReceivingLineId { get; set; }

    /// <summary>結びつけた仕入返品の明細の Id（結びつかない行は null）。</summary>
    public int? PurchaseReturnLineId { get; set; }

    /// <summary>入荷または返品の明細に結びつく行か。</summary>
    public bool IsLinked => ReceivingLineId != null || PurchaseReturnLineId != null;

    /// <summary>商品の Id（入荷・返品に結びつく行だけ）。</summary>
    public int? ProductId { get; set; }

    /// <summary>勘定科目の Id（入荷に結びつかない行だけ）。</summary>
    public int? AccountId { get; set; }

    /// <summary>品名（入荷に結びつく行）または摘要。</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>単位（入荷に結びつく行。入荷した単位）。</summary>
    public string? Unit { get; set; }

    /// <summary>換算数量（入荷に結びつく行。1つが基準単位いくつか）。</summary>
    public decimal ConversionQuantity { get; set; } = 1;

    /// <summary>請求数量（入荷した単位。返品の行はマイナス。結びつかない行は 0）。</summary>
    public decimal Quantity { get; set; }

    /// <summary>請求数量（基準単位）。</summary>
    public decimal BaseQuantity => Quantity * ConversionQuantity;

    /// <summary>請求書の単価（税抜。結びつかない行は 0）。</summary>
    public decimal UnitPrice { get; set; }

    /// <summary>税区分。</summary>
    public TaxCategory TaxCategory { get; set; }

    /// <summary>請求書の金額（税抜。円。返品の行はマイナス）。</summary>
    public decimal Amount { get; set; }

    /// <summary>入荷・返品の暫定の金額（税抜。結びつく行だけ。返品の行はマイナス）。</summary>
    public decimal ProvisionalAmount { get; set; }

    /// <summary>消費税を計算する日付（結びつく行は入荷日、結びつかない行は請求日）。保存しない。</summary>
    internal DateOnly TaxDate { get; set; }
}

/// <summary>請求書の税率ごとの金額と消費税。確定した時点の値を保存する。</summary>
public class SupplierInvoiceTax
{
    /// <summary>主キー。</summary>
    public int Id { get; set; }

    /// <summary>請求書の Id。</summary>
    public int SupplierInvoiceId { get; set; }

    /// <summary>税区分。</summary>
    public TaxCategory TaxCategory { get; set; }

    /// <summary>税率（0.10 は10%）。</summary>
    public decimal TaxRate { get; set; }

    /// <summary>この税率の税抜金額。</summary>
    public decimal AmountExcludingTax { get; set; }

    /// <summary>この税率の消費税額（請求書に書かれた額。書かれていなければ自社の計算）。</summary>
    public decimal TaxAmount { get; set; }

    /// <summary>自社の計算による消費税額（請求書の額との差を、画面で知らせる）。</summary>
    public decimal CalculatedTaxAmount { get; set; }

    /// <summary>請求書に書かれた額を入力したか。</summary>
    public bool IsEntered { get; set; }
}
