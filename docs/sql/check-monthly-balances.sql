-- 月次残高の照合。
-- 月次残高（MonthlyBalances）は仕訳から求められる集計。仕訳を SQL で直接直したときや、障害のあとはこの SQL を実行する。
-- 1行も返らなければ、月次残高は仕訳の集計と一致している。
-- 返った行は、MonthlyDebit/MonthlyCredit（月次残高の値）と JournalDebit/JournalCredit（仕訳から求めた値）が食い違う（どちらかが NULL なら、その行が片方にしかない）。
WITH j AS (
    SELECT DATEFROMPARTS(YEAR(e.[EntryDate]), MONTH(e.[EntryDate]), 1) AS [MonthStart], l.[AccountId], ISNULL(l.[CustomerId], 0) AS [CustomerId], ISNULL(l.[SupplierId], 0) AS [SupplierId],
           SUM(l.[Debit]) AS [Debit], SUM(l.[Credit]) AS [Credit]
    FROM [JournalLines] l
    INNER JOIN [JournalEntries] e ON e.[Id] = l.[JournalEntryId]
    GROUP BY DATEFROMPARTS(YEAR(e.[EntryDate]), MONTH(e.[EntryDate]), 1), l.[AccountId], ISNULL(l.[CustomerId], 0), ISNULL(l.[SupplierId], 0)
)
SELECT COALESCE(m.[MonthStart], j.[MonthStart]) AS [MonthStart], COALESCE(m.[AccountId], j.[AccountId]) AS [AccountId], COALESCE(m.[CustomerId], j.[CustomerId]) AS [CustomerId], COALESCE(m.[SupplierId], j.[SupplierId]) AS [SupplierId],
       m.[Debit] AS [MonthlyDebit], j.[Debit] AS [JournalDebit], m.[Credit] AS [MonthlyCredit], j.[Credit] AS [JournalCredit]
FROM [MonthlyBalances] m
FULL OUTER JOIN j ON j.[MonthStart] = m.[MonthStart] AND j.[AccountId] = m.[AccountId] AND j.[CustomerId] = m.[CustomerId] AND j.[SupplierId] = m.[SupplierId]
WHERE m.[Id] IS NULL OR j.[AccountId] IS NULL OR m.[Debit] <> j.[Debit] OR m.[Credit] <> j.[Credit];
