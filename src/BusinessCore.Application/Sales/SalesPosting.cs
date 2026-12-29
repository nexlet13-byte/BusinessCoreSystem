using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Billing;
using BusinessCore.Application.Accounting;
using BusinessCore.Application.Common;
using BusinessCore.Application.Lookup;
using BusinessCore.Application.Reports;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Sales;

/// <summary>
/// 売上の計上（仕訳づくり）と、売上伝票の読み込み・保存の共通処理。出荷・直接売上・訂正が同じ手順で計上する。
/// 在庫管理品を出荷した伝票は、計上のときに売上原価の仕訳（売上の仕訳とは別）も付ける。
/// </summary>
/// <param name="db">データベース。</param>
/// <param name="numbers">伝票番号の採番。</param>
/// <param name="prints">印字するマスタの内容。</param>
/// <param name="inventory">在庫と売上伝票のつなぎ（売上原価の仕訳）。</param>
public sealed class SalesPosting(IAppDbContext db, IDocumentNumberGenerator numbers, PrintSnapshotFactory prints, SalesInventoryService inventory)
{
    /// <summary>出荷した時点の会社と得意先の内容を伝票に残す（納品書を再発行しても変わらないように）。</summary>
    /// <param name="slip">登録する伝票。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    internal async Task RecordPrintSnapshotAsync(SalesSlip slip, CancellationToken ct)
        => slip.RecordPrintSnapshot((await prints.ForSlipAsync(slip, ct))?.ToJson());

    /// <summary>請求日が計上日より前でないかを確かめる。</summary>
    /// <param name="billingDate">請求日の指定。</param>
    /// <param name="salesDate">計上日。</param>
    internal static void CheckBillingDate(DateOnly? billingDate, DateOnly salesDate)
    {
        if (billingDate < salesDate)
        {
            throw new DomainException($"請求日は計上日（{salesDate:yyyy/MM/dd}）以降にしてください。");
        }
    }

    /// <summary>
    /// 売上を計上して仕訳を作る：借方 売掛金（税込）／貸方 売上（税抜）、仮受消費税。
    /// 在庫を払い出した行があれば、売上原価の仕訳（借方 売上原価／貸方 商品）も、同じ日付で付ける。
    /// </summary>
    /// <param name="slip">伝票。</param>
    /// <param name="salesDate">計上日。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    internal async Task PostAsync(SalesSlip slip, DateOnly salesDate, CancellationToken ct)
    {
        await OpeningBalances.EnsureAfterCutoverAsync(db, [slip.CustomerId, slip.BillingCustomerId], salesDate, ct);
        var accounts = await SalesAccountsAsync(ct);
        var journalNumber = await numbers.NextAsync(DocumentType.Journal, ct);

        // 現金の得意先の売上は、請求せず、売上と同時に現金を受け取る。
        var settlement = await db.Customers.AsNoTracking().Where(c => c.Id == slip.CustomerId).Select(c => c.SettlementType).SingleAsync(ct);
        if (settlement == SettlementType.Cash)
        {
            slip.MarkCashSale();
        }

        slip.Post(salesDate, posted => SalesJournal(posted, journalNumber, salesDate, accounts));
        await inventory.AttachCostJournalAsync(slip, salesDate, ct);
        await AddCashReceiptAsync(slip, salesDate, ct);
    }

    /// <summary>
    /// 現金売りの伝票なら、売上と同時に現金の入金を登録する（借方 現金／貸方 売掛金）。
    /// 返品などで税込額がマイナスの伝票は、現金の払戻し（借方 売掛金／貸方 現金）を登録する。税込額が 0 の伝票（サンプルだけの伝票）は、入金を作らない。
    /// </summary>
    /// <param name="slip">計上した伝票。</param>
    /// <param name="date">入金日（売上の計上日）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    internal async Task AddCashReceiptAsync(SalesSlip slip, DateOnly date, CancellationToken ct)
    {
        if (!slip.IsCashSale || slip.AmountIncludingTax == 0)
        {
            return;
        }

        string[] codes = [SystemAccountCodes.Cash, SystemAccountCodes.AccountsReceivable];
        var accounts = await db.Accounts.AsNoTracking().Where(a => codes.Contains(a.Code)).ToDictionaryAsync(a => a.Code, a => a.Id, ct);
        var categoryName = await db.LineCategories.AsNoTracking()
            .Where(c => c.SlipKind == SlipKind.Receipt && c.Behavior == LineBehavior.Cash && c.IsActive)
            .OrderBy(c => c.Code).Select(c => c.Name).FirstOrDefaultAsync(ct) ?? "現金";
        var journalNumber = await numbers.NextAsync(DocumentType.Journal, ct);
        var receipt = Receipt.RegisterCashSale(
            await numbers.NextAsync(DocumentType.Receipt, ct), slip, date, categoryName,
            r => r.Total > 0
                ? JournalEntry.Create(
                    JournalSourceType.Receipt,
                    journalNumber, date, $"入金 {r.ReceiptNumber}",
                    [
                        JournalLine.OfDebit(accounts[SystemAccountCodes.Cash], r.Total),
                        JournalLine.OfCredit(accounts[SystemAccountCodes.AccountsReceivable], r.Total, r.CustomerId),
                    ])
                : JournalEntry.Create(
                    JournalSourceType.Receipt,
                    journalNumber, date, $"現金払戻し {r.ReceiptNumber}",
                    [
                        JournalLine.OfDebit(accounts[SystemAccountCodes.AccountsReceivable], -r.Total, r.CustomerId),
                        JournalLine.OfCredit(accounts[SystemAccountCodes.Cash], -r.Total),
                    ]));
        db.Receipts.Add(receipt);
    }

    /// <summary>
    /// 現金売りの伝票を赤伝で取り消す（または訂正する）とき、元の伝票の現金の入金も取り消す。
    /// 現金売りでない伝票は何もしない。
    /// </summary>
    /// <param name="original">元の伝票。</param>
    /// <param name="date">取消の日付（赤伝の日付）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    internal async Task ReverseCashReceiptAsync(SalesSlip original, DateOnly date, CancellationToken ct)
    {
        if (!original.IsCashSale)
        {
            return;
        }

        var receipt = await db.Receipts.Include(r => r.Lines).Include(r => r.JournalEntry!).ThenInclude(j => j.Lines)
            .FirstOrDefaultAsync(r => r.SalesSlipId == original.Id && r.ReversalOfId == null && !r.IsReversed, ct);
        if (receipt is null)
        {
            return;
        }

        var number = await numbers.NextAsync(DocumentType.Receipt, ct);
        var journalNumber = await numbers.NextAsync(DocumentType.Journal, ct);
        db.Receipts.Add(receipt.Reverse(
            number, date, j => j.Reverse(journalNumber, date, $"入金の取消 {number}（元 {receipt.ReceiptNumber}）")));
    }

    /// <summary>売上の仕訳で使う勘定科目の Id を読み込む。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>勘定科目コードと Id。</returns>
    internal async Task<Dictionary<string, int>> SalesAccountsAsync(CancellationToken ct)
    {
        string[] codes = [SystemAccountCodes.AccountsReceivable, SystemAccountCodes.Sales, SystemAccountCodes.ProvisionalTaxReceived];
        return await db.Accounts.AsNoTracking()
            .Where(a => codes.Contains(a.Code))
            .ToDictionaryAsync(a => a.Code, a => a.Id, ct);
    }

    /// <summary>売上の仕訳を作る。</summary>
    /// <param name="posted">計上した伝票。</param>
    /// <param name="number">仕訳番号。</param>
    /// <param name="date">計上日。</param>
    /// <param name="accounts">勘定科目コードと Id。</param>
    /// <returns>仕訳。</returns>
    internal static JournalEntry SalesJournal(
        SalesSlip posted, string number, DateOnly date, Dictionary<string, int> accounts)
        => JournalEntry.Create(
            JournalSourceType.Sales,
            number, date, $"売上 {posted.SlipNumber}",
            [
                JournalLine.OfDebit(accounts[SystemAccountCodes.AccountsReceivable], posted.AmountIncludingTax, posted.BillingCustomerId),
                JournalLine.OfCredit(accounts[SystemAccountCodes.Sales], posted.AmountExcludingTax),
                JournalLine.OfCredit(accounts[SystemAccountCodes.ProvisionalTaxReceived], posted.TaxAmount),
            ]);

    /// <summary>出荷の入力から手入力の消費税をまとめる。</summary>
    /// <param name="input">入力内容。</param>
    /// <returns>税区分ごとの消費税額。</returns>
    internal static Dictionary<TaxCategory, decimal> Entered(SalesSlipInput input) => Entered(input.TaxAdjustments);

    /// <summary>手入力の消費税を税区分ごとにまとめる。</summary>
    /// <param name="adjustments">入力された消費税額。</param>
    /// <returns>税区分ごとの消費税額。</returns>
    internal static Dictionary<TaxCategory, decimal> Entered(IEnumerable<TaxAdjustmentInput> adjustments)
        => adjustments
            .Where(a => a.TaxAmount.HasValue)
            .GroupBy(a => a.TaxCategory)
            .ToDictionary(g => g.Key, g => g.Last().TaxAmount!.Value);

    /// <summary>明細を含めて受注を読み込む。</summary>
    /// <param name="query">受注の問い合わせ。</param>
    /// <param name="id">受注の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>受注。</returns>
    internal static async Task<SalesOrder> FindOrderAsync(IQueryable<SalesOrder> query, int id, CancellationToken ct)
        => await query.Include(o => o.Lines).Include(o => o.TaxAdjustments).SingleOrDefaultAsync(o => o.Id == id, ct)
            ?? throw NotFoundException.For<SalesOrder>(id);

    /// <summary>明細と税と仕訳を含めて伝票を読み込む。</summary>
    /// <param name="query">伝票の問い合わせ。</param>
    /// <param name="id">伝票の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>伝票。</returns>
    internal static async Task<SalesSlip> FindAsync(IQueryable<SalesSlip> query, int id, CancellationToken ct)
        => await query.Include(s => s.Lines).Include(s => s.Taxes).Include(s => s.JournalEntry!).ThenInclude(j => j.Lines)
            .Include(s => s.CostJournalEntry!).ThenInclude(j => j.Lines)
            .SingleOrDefaultAsync(s => s.Id == id, ct)
            ?? throw NotFoundException.For<SalesSlip>(id);

    /// <summary>画面を開いた時点の行バージョンを設定する。</summary>
    /// <param name="slip">伝票。</param>
    /// <param name="rowVersion">行バージョン。</param>
    internal void SetRowVersion(SalesSlip slip, string? rowVersion)
    {
        db.SetOriginalRowVersion(slip, rowVersion);
    }

    /// <summary>変更を保存し、同時更新は分かるエラーにする。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    internal async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyException("他のユーザーが先に更新しました。画面を開き直してから、もう一度操作してください。", ex);
        }
    }
}
