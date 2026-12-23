using BusinessCore.Application.Abstractions;
using BusinessCore.Domain.Accounting;

namespace BusinessCore.Application.Billing;

/// <summary>売掛金の1行（月次残高の1行か仕訳の1行。既存の入金の明細 ReceiptLine とは別）。データベースの検索（相関サブクエリを含む）で使うので、コンストラクタではなくプロパティの初期化で作る。</summary>
internal sealed class ReceivableEntryLine
{
    /// <summary>補助の得意先（請求先）の Id。</summary>
    public int CustomerId { get; init; }

    /// <summary>借方から貸方を引いた金額（売掛金が増えればプラス）。</summary>
    public decimal Amount { get; init; }
}

/// <summary>
/// 売掛金の残高を求めるための共通の問い合わせ（売上・入金・赤伝・開始残高・締めの調整を含む）。
/// 月ごとの集計（月次残高）を足し上げるので、仕訳が増えても読む行数は得意先の月数程度で済む。
/// 得意先の残高・元帳の前期繰越・残高一覧の前月末残高・貸倒れや切替の確認は、ここから求める。
/// 残高一覧の当月分と年齢表の赤伝の付け替えは、仕訳ごとに見るので、別に集計する。
/// </summary>
internal static class ReceivableLedger
{
    /// <summary>全期間の売掛金（日付の指定なし）。月次残高だけから求める（得意先ごとの相関サブクエリにも使うので、仕訳とは UNION にしない）。</summary>
    /// <param name="db">データベース。</param>
    /// <returns>月ごとの借方から貸方を引いた金額の問い合わせ（合計すると得意先の残高）。</returns>
    public static IQueryable<ReceivableEntryLine> Total(IAppDbContext db)
        => Monthly(db).Select(b => new ReceivableEntryLine { CustomerId = b.CustomerId, Amount = b.Debit - b.Credit });

    /// <summary>
    /// 指定日より前（その日を含まない）の売掛金。その日の月の初日より前は月次残高、月の初日から前日までは仕訳から求める。
    /// 「D 以前」は、呼び出し側で翌日を渡して「翌日より前」にする（<see cref="Through"/>）。
    /// 月次残高と仕訳の UNION ALL なので、得意先ごとの相関サブクエリには使わない（そのときは <see cref="Total"/>）。
    /// </summary>
    /// <param name="db">データベース。</param>
    /// <param name="date">この日より前を求める。</param>
    /// <returns>借方から貸方を引いた金額の問い合わせ（合計すると得意先の残高）。</returns>
    public static IQueryable<ReceivableEntryLine> Before(IAppDbContext db, DateOnly date)
    {
        // 月の初日は C# で求めて定数としてクエリに渡す（式の中で日付を組み立てない）。
        var monthStart = new DateOnly(date.Year, date.Month, 1);
        var months = Monthly(db).Where(b => b.MonthStart < monthStart)
            .Select(b => new ReceivableEntryLine { CustomerId = b.CustomerId, Amount = b.Debit - b.Credit });
        var days = from entry in db.JournalEntries
                   where entry.EntryDate >= monthStart && entry.EntryDate < date
                   from line in entry.Lines
                   join account in db.Accounts on line.AccountId equals account.Id
                   where account.Code == SystemAccountCodes.AccountsReceivable && line.CustomerId != null
                   select new ReceivableEntryLine { CustomerId = line.CustomerId!.Value, Amount = line.Debit - line.Credit };
        return months.Concat(days);
    }

    /// <summary>指定日以前（その日を含む）の売掛金。翌日より前として <see cref="Before"/> で求める（最大の日付なら全期間）。</summary>
    /// <param name="db">データベース。</param>
    /// <param name="date">この日以前を求める。</param>
    /// <returns>借方から貸方を引いた金額の問い合わせ（合計すると得意先の残高）。</returns>
    public static IQueryable<ReceivableEntryLine> Through(IAppDbContext db, DateOnly date)
        => date == DateOnly.MaxValue ? Total(db) : Before(db, date.AddDays(1));

    /// <summary>売掛金の勘定の、得意先（請求先）つきの月次残高の行。</summary>
    /// <param name="db">データベース。</param>
    /// <returns>月次残高の問い合わせ。</returns>
    private static IQueryable<MonthlyBalance> Monthly(IAppDbContext db)
        => from b in db.MonthlyBalances
           join account in db.Accounts on b.AccountId equals account.Id
           where account.Code == SystemAccountCodes.AccountsReceivable && b.CustomerId != MonthlyBalance.NoCustomer
           select b;
}
