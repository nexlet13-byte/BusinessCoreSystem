using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Billing;
using BusinessCore.Application.Accounting;
using BusinessCore.Application.Common;
using BusinessCore.Application.Lookup;
using BusinessCore.Application.Reports;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Sales;

/// <summary>
/// 登録済みの出荷・売上伝票への操作（検収・赤伝・訂正・出荷取消・請求日の変更）。
/// 1つの操作（受注残の更新、伝票、仕訳）は1回の保存でまとめて反映する。
/// 在庫を払い出した伝票の赤伝・訂正・出荷取消は、同じトランザクションで、払い出したときの原価のまま在庫に戻す。
/// </summary>
/// <param name="db">データベース。</param>
/// <param name="numbers">伝票番号の採番。</param>
/// <param name="queries">伝票の照会。</param>
/// <param name="posting">売上の計上と保存の共通処理。</param>
/// <param name="inventory">在庫と売上伝票のつなぎ（在庫の戻しと売上原価の仕訳）。</param>
/// <param name="timeProvider">今日の日付を決める時計。</param>
public sealed class SalesSlipService(
    IAppDbContext db, IDocumentNumberGenerator numbers, SalesSlipQueryService queries, SalesPosting posting, SalesInventoryService inventory,
    TimeProvider timeProvider)
{
    /// <summary>未請求の伝票の請求日を変える。</summary>
    /// <param name="id">伝票の Id。</param>
    /// <param name="date">新しい請求日。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task ChangeBillingDateAsync(int id, DateOnly date, string rowVersion, CancellationToken ct = default)
    {
        var slip = await SalesPosting.FindAsync(db.SalesSlips, id, ct);
        slip.ChangeBillingDate(date);
        posting.SetRowVersion(slip, rowVersion);
        await posting.SaveAsync(ct);
    }

    /// <summary>検収基準の出荷を、検収日で売上に計上する。</summary>
    /// <param name="id">伝票の Id。</param>
    /// <param name="acceptanceDate">検収日。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task AcceptAsync(int id, DateOnly acceptanceDate, string rowVersion, CancellationToken ct = default)
    {
        var slip = await SalesPosting.FindAsync(db.SalesSlips, id, ct);
        await posting.PostAsync(slip, acceptanceDate, ct);
        posting.SetRowVersion(slip, rowVersion);
        await posting.SaveAsync(ct);
    }

    /// <summary>計上済みの伝票を赤伝で取り消す。戻り値は赤伝の Id。</summary>
    /// <param name="id">伝票の Id。</param>
    /// <param name="date">赤伝の日付。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>赤伝の Id。</returns>
    public async Task<int> ReverseAsync(int id, DateOnly date, string rowVersion, CancellationToken ct = default)
    {
        string? redNumber = null;
        SalesSlip? saved = null;
        await db.ExecuteInTransactionAsync(
            async token =>
            {
                var slip = await SalesPosting.FindAsync(db.SalesSlips, id, token);
                var order = slip.SalesOrderId is { } orderId ? await SalesPosting.FindOrderAsync(db.SalesOrders, orderId, token) : null;
                var slipNumber = await numbers.NextAsync(DocumentType.SalesSlip, token);
                var journalNumber = await numbers.NextAsync(DocumentType.Journal, token);
                redNumber = slipNumber;

                var red = slip.Reverse(
                    slipNumber, date, order,
                    original => original.Reverse(journalNumber, date, $"売上の取消 {slipNumber}（元伝票 {slip.SlipNumber}）"));

                db.SalesSlips.Add(red);
                // 払い出した在庫を、出したときの原価のまま戻し、売上原価の仕訳も打ち消す。
                // 受払の日付は、出荷日より前にならないようにする（起票日が出荷日より前の伝票でも、受払簿の順が逆にならない）。
                await inventory.ReturnAsync(slip, red.SlipNumber, date > slip.ShipmentDate ? date : slip.ShipmentDate, token);
                await inventory.ReverseCostJournalAsync(slip, red, date, token);
                await posting.ReverseCashReceiptAsync(slip, date, token);
                if (order is not null)
                {
                    db.MarkModified(order);
                }

                posting.SetRowVersion(slip, rowVersion);
                await posting.SaveAsync(token);
                saved = red;
                return 0;
            },
            async token => redNumber is not null && await db.SalesSlips.AnyAsync(s => s.SlipNumber == redNumber, token),
            ct);
        return saved!.Id;
    }

    /// <summary>訂正の画面の初期値（現在の明細）。</summary>
    /// <param name="id">伝票の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>伝票の詳細と訂正の入力の初期値。</returns>
    public async Task<(SalesSlipDetail Detail, SlipCorrectionInput Input)> PrepareCorrectionAsync(int id, CancellationToken ct = default)
    {
        var detail = await queries.GetDetailAsync(id, ct);
        if (!detail.Slip.CanCorrect)
        {
            throw new DomainException("訂正できるのは、計上済みで請求前の伝票だけです。");
        }

        var input = new SlipCorrectionInput
        {
            RowVersion = detail.RowVersion,
            Lines = detail.Slip.Lines.OrderBy(l => l.LineNo).Select(l => new SlipCorrectionLineInput
            {
                LineNo = l.LineNo,
                Quantity = l.Quantity,
                UnitPrice = l.UnitPrice,
                // 金額の欄は、直接変えた金額と調整の額だけを入れる。値引きなどはプラスで表示する。
                Amount = l.Behavior switch
                {
                    Domain.Masters.LineBehavior.TaxAdjust => l.TaxDelta,
                    Domain.Masters.LineBehavior.AmountAdjust => l.Amount,
                    _ => l.IsAmountOverridden ? Math.Abs(l.Amount) : null,
                },
            }).ToList(),
        };
        return (detail, input);
    }

    /// <summary>請求前の伝票を訂正する（赤伝と訂正後の伝票を作る）。戻り値は訂正後の伝票の Id。</summary>
    /// <param name="id">伝票の Id。</param>
    /// <param name="input">訂正内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>訂正後の伝票の Id。</returns>
    public async Task<int> CorrectAsync(int id, SlipCorrectionInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        string? correctedNumber = null;
        SalesSlip? saved = null;
        await db.ExecuteInTransactionAsync(
            async token =>
            {
                var slip = await SalesPosting.FindAsync(db.SalesSlips, id, token);
                var order = slip.SalesOrderId is { } orderId ? await SalesPosting.FindOrderAsync(db.SalesOrders, orderId, token) : null;
                var redNumber = await numbers.NextAsync(DocumentType.SalesSlip, token);
                correctedNumber = await numbers.NextAsync(DocumentType.SalesSlip, token);
                var reverseNumber = await numbers.NextAsync(DocumentType.Journal, token);
                var journalNumber = await numbers.NextAsync(DocumentType.Journal, token);
                var accounts = await posting.SalesAccountsAsync(token);
                var date = slip.SalesDate ?? throw new DomainException("訂正できるのは、計上済みで請求前の伝票だけです。");

                var (red, corrected) = slip.Correct(
                    redNumber, correctedNumber,
                    input.Lines.Select(l => new SlipLineCorrection(l.LineNo, l.Quantity ?? 0, l.UnitPrice ?? 0, l.Amount)).ToList(),
                    order,
                    original => original.Reverse(reverseNumber, date, $"売上の訂正 {redNumber}（元伝票 {slip.SlipNumber}）"),
                    posted => SalesPosting.SalesJournal(posted, journalNumber, date, accounts));

                db.SalesSlips.Add(red);
                db.SalesSlips.Add(corrected);
                // 在庫は、数量が変わらない行は動かさず、減った分は元の原価で戻し、増えた分は今の原価で払い出す。
                // 売上原価の仕訳は、元の仕訳を赤仕訳で打ち消し、訂正後の原価で作り直す。
                await inventory.CorrectAsync(slip, red, corrected, date > slip.ShipmentDate ? date : slip.ShipmentDate, token);
                await inventory.ReverseCostJournalAsync(slip, red, date, token);
                await inventory.AttachCostJournalAsync(corrected, date, token);
                // 現金売りは、元の入金を取り消し、訂正後の金額で入金を登録し直す。
                await posting.ReverseCashReceiptAsync(slip, date, token);
                await posting.AddCashReceiptAsync(corrected, date, token);
                if (order is not null)
                {
                    db.MarkModified(order);
                }

                posting.SetRowVersion(slip, input.RowVersion);
                await posting.SaveAsync(token);
                saved = corrected;
                return 0;
            },
            async token => correctedNumber is not null && await db.SalesSlips.AnyAsync(s => s.SlipNumber == correctedNumber, token),
            ct);
        return saved!.Id;
    }

    /// <summary>未検収の出荷を取り消して、受注残に戻す。</summary>
    /// <param name="id">伝票の Id。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task CancelShipmentAsync(int id, string rowVersion, CancellationToken ct = default)
    {
        string? slipNumber = null;
        await db.ExecuteInTransactionAsync(
            async token =>
            {
                var slip = await SalesPosting.FindAsync(db.SalesSlips, id, token);
                slipNumber = slip.SlipNumber;
                var order = slip.SalesOrderId is { } orderId ? await SalesPosting.FindOrderAsync(db.SalesOrders, orderId, token) : null;
                slip.CancelShipment(order);
                // 払い出した在庫を、出したときの原価のまま戻す（受払の日付は、出荷日と今日の遅いほう）。
                var today = timeProvider.Today();
                await inventory.ReturnAsync(slip, slip.SlipNumber, slip.ShipmentDate > today ? slip.ShipmentDate : today, token);
                if (order is not null)
                {
                    db.MarkModified(order);
                }

                posting.SetRowVersion(slip, rowVersion);
                await posting.SaveAsync(token);
                return 0;
            },
            async token => slipNumber is not null && await db.SalesSlips.AnyAsync(s => s.SlipNumber == slipNumber && s.Status == SalesSlipStatus.Cancelled, token),
            ct);
    }
}
