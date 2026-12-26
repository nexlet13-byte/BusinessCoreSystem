namespace BusinessCore.Application.Accounting;

/// <summary>月次残高と仕訳の食い違い1行。月次残高と仕訳のどちらかにしかない行は、その側の金額が null。</summary>
/// <param name="MonthStart">月初の日付。</param>
/// <param name="AccountCode">勘定科目のコード。</param>
/// <param name="AccountName">勘定科目の名称。</param>
/// <param name="CustomerCode">補助の得意先または仕入先のコード（補助なしは null）。</param>
/// <param name="CustomerName">補助の得意先または仕入先の名称（補助なしは null）。</param>
/// <param name="MonthlyDebit">月次残高の借方。</param>
/// <param name="MonthlyCredit">月次残高の貸方。</param>
/// <param name="JournalDebit">仕訳から求めた借方。</param>
/// <param name="JournalCredit">仕訳から求めた貸方。</param>
public sealed record MonthlyBalanceMismatch(
    DateOnly MonthStart, string AccountCode, string AccountName, string? CustomerCode, string? CustomerName,
    decimal? MonthlyDebit, decimal? MonthlyCredit, decimal? JournalDebit, decimal? JournalCredit)
{
    /// <summary>月次残高にない行か。</summary>
    public bool MissingInMonthly => MonthlyDebit is null;

    /// <summary>仕訳にない（月次残高にだけある）行か。</summary>
    public bool MissingInJournals => JournalDebit is null;
}

/// <summary>月次残高の照合の結果。</summary>
/// <param name="MonthlyRows">月次残高の行数。</param>
/// <param name="JournalRows">仕訳から求めた行数。</param>
/// <param name="MismatchCount">食い違う行の数（月次残高だけ・仕訳だけの行を含む）。</param>
/// <param name="Mismatches">食い違う行（画面に出す分だけ。多いときは先頭から）。</param>
public sealed record MonthlyBalanceCheck(int MonthlyRows, int JournalRows, int MismatchCount, IReadOnlyList<MonthlyBalanceMismatch> Mismatches);

/// <summary>月次残高の作り直しの結果。</summary>
/// <param name="RowsBefore">作り直す前の行数。</param>
/// <param name="RowsAfter">作り直した後の行数。</param>
/// <param name="Fixed">作り直しで直った（食い違っていた）行の数。</param>
public sealed record MonthlyBalanceRebuildResult(int RowsBefore, int RowsAfter, int Fixed);

/// <summary>
/// 月次残高の保守（残高再計算）。EF を通らない変更（SQL での直接の修正など）や障害で、月次残高が仕訳とずれたときに使う。
/// 仕訳が正で、月次残高は仕訳から作り直せる。
/// </summary>
public interface IMonthlyBalanceMaintenance
{
    /// <summary>月次残高と、仕訳から求めた値を突き合わせる（何も変えない）。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>照合の結果。</returns>
    Task<MonthlyBalanceCheck> CheckAsync(CancellationToken ct = default);

    /// <summary>
    /// 仕訳から月次残高を作り直す。作り直しの間、仕訳を含む保存は待たされる（待ちきれなければ「再計算中」のエラー）。
    /// 仕訳を保存している処理が終わらないときは、作り直せずにエラーになる。
    /// </summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>作り直しの結果。</returns>
    Task<MonthlyBalanceRebuildResult> RebuildAsync(CancellationToken ct = default);
}
