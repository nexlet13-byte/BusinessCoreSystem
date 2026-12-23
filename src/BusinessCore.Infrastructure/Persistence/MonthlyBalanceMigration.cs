namespace BusinessCore.Infrastructure.Persistence;

/// <summary>月次残高の移行で使う SQL。照合の SQL は docs/sql/check-monthly-balances.sql。</summary>
public static class MonthlyBalanceMigration
{
    /// <summary>今ある仕訳明細から、月次残高の行を作る（空のテーブルに対して）。マイグレーション AddMonthlyBalances が使う。移行の内容なので、あとから書き換えない。</summary>
    public const string BackfillSql = """
        INSERT INTO [MonthlyBalances] ([MonthStart], [AccountId], [CustomerId], [Debit], [Credit])
        SELECT DATEFROMPARTS(YEAR(e.[EntryDate]), MONTH(e.[EntryDate]), 1), l.[AccountId], ISNULL(l.[CustomerId], 0), SUM(l.[Debit]), SUM(l.[Credit])
        FROM [JournalLines] l
        INNER JOIN [JournalEntries] e ON e.[Id] = l.[JournalEntryId]
        GROUP BY DATEFROMPARTS(YEAR(e.[EntryDate]), MONTH(e.[EntryDate]), 1), l.[AccountId], ISNULL(l.[CustomerId], 0)
        ORDER BY l.[AccountId], ISNULL(l.[CustomerId], 0), DATEFROMPARTS(YEAR(e.[EntryDate]), MONTH(e.[EntryDate]), 1);
        """;
}
