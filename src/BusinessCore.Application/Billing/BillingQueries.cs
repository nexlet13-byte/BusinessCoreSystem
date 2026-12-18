using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Sales;

namespace BusinessCore.Application.Billing;

/// <summary>
/// 請求に関わる問い合わせの共通の条件。「どの売上と入金が請求の対象か」の判定を1か所にして、
/// 新しい除外（現金売りなど）を足したときに、画面や帳票の間で食い違わないようにする。
/// <para>
/// 「未請求の売上」を数える問い合わせは、見る目的が違うので、あえて条件が少しずつ違う（共通にしない）。
/// 入力画面の取引状況（<c>CustomerBalanceService</c>）は、請求先単位で、売上日がある請求前の伝票（いまの規則では <see cref="Billable"/> と同じ集合だが、
/// 「売上を計上した」という意図で書いている）。残高一覧の未請求（<c>ReceivableBalanceService</c>）は、月末までに計上して、
/// 月末までの締日の請求書に載せていない伝票。得意先の変更の確認（<c>CustomerService</c>）は、請求先ではなく得意先単位で、検収前の伝票も含む取消以外の請求前の伝票。
/// いずれも現金売りは除く。
/// </para>
/// </summary>
internal static class BillingQueries
{
    /// <summary>
    /// まだ請求書に載せていない、手入力の入金（請求の繰越や、請求前の入金に数える入金）。名前は「請求書に載っていない」だけに見えるが、
    /// 現金売りの入金（売上と同時に自動で登録し、売上伝票に結んだもの）は、請求書を作らないので含めない。
    /// 入金の取消（マイナスの入金）は含む。現金売りの入金の取消は、元の売上伝票を引き継ぐので含まれない。
    /// </summary>
    /// <param name="receipts">入金の問い合わせ。</param>
    /// <returns>絞り込んだ問い合わせ。</returns>
    public static IQueryable<Receipt> NotInvoiced(this IQueryable<Receipt> receipts)
        => receipts.Where(r => r.InvoiceId == null && r.SalesSlipId == null);

    /// <summary>
    /// 請求の締めの対象になる売上伝票（請求日があり、まだ請求書に載せていない、計上済みの伝票と、赤伝で取り消した元の伝票）。
    /// 現金売りは請求日を付けないので含まれない。締日までの絞り込みは、呼び出し側でする。
    /// </summary>
    /// <param name="slips">売上伝票の問い合わせ。</param>
    /// <returns>絞り込んだ問い合わせ。</returns>
    public static IQueryable<SalesSlip> Billable(this IQueryable<SalesSlip> slips)
        => slips.Where(s => s.InvoiceId == null && s.BillingDate != null
            && (s.Status == SalesSlipStatus.Posted || s.Status == SalesSlipStatus.Reversed));
}
