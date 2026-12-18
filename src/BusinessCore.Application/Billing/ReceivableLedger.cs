using BusinessCore.Application.Abstractions;
using BusinessCore.Domain.Accounting;

namespace BusinessCore.Application.Billing;

/// <summary>売掛金の仕訳の1行（既存の入金の明細 ReceiptLine とは別）。データベースの検索（相関サブクエリを含む）で使うので、コンストラクタではなくプロパティの初期化で作る。</summary>
internal sealed class ReceivableEntryLine
{
    /// <summary>補助の得意先（請求先）の Id。</summary>
    public int CustomerId { get; init; }

    /// <summary>仕訳の日付。</summary>
    public DateOnly EntryDate { get; init; }

    /// <summary>借方から貸方を引いた金額（売掛金が増えればプラス）。</summary>
    public decimal Amount { get; init; }
}

/// <summary>
/// 売掛金の残高を仕訳から求めるための共通の問い合わせ（売上・入金・赤伝・開始残高・締めの調整を含む）。
/// 得意先の残高・元帳の前期繰越・残高一覧の前月末残高・貸倒れや切替の確認は、ここから求める。
/// 残高一覧の当月分と年齢表は、借方と貸方を分けて、仕訳ごとに見るので、別に集計する。
/// </summary>
internal static class ReceivableLedger
{
    /// <summary>売掛金の勘定の、得意先（請求先）つきの仕訳の行。合計すると、得意先の売掛金の残高になる。</summary>
    /// <param name="db">データベース。</param>
    /// <returns>仕訳の行の問い合わせ。</returns>
    public static IQueryable<ReceivableEntryLine> Lines(IAppDbContext db)
        => from entry in db.JournalEntries
           from line in entry.Lines
           join account in db.Accounts on line.AccountId equals account.Id
           where account.Code == SystemAccountCodes.AccountsReceivable && line.CustomerId != null
           select new ReceivableEntryLine { CustomerId = line.CustomerId!.Value, EntryDate = entry.EntryDate, Amount = line.Debit - line.Credit };
}
