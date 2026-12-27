-- 仕入先のない買掛金（科目コード 2110）の仕訳明細の一覧。
-- 入金の「相殺」に仕入先を指定させる前（Phase 3 PR2b より前）に登録した相殺は、買掛金を仕入先なしで借方に計上している。
-- 仕入先ごとの買掛金の残高を求めるには、これらの行を仕入先ごとの開始残高へ移す必要がある（手順は docs/design/05-business-rules.md「相殺の仕入先」）。
-- 1行も返らなければ、移す行はない。
SELECT e.[EntryDate], e.[EntryNumber], e.[Description], l.[Id] AS [JournalLineId], l.[Debit], l.[Credit]
FROM [JournalLines] l
INNER JOIN [JournalEntries] e ON e.[Id] = l.[JournalEntryId]
INNER JOIN [Accounts] a ON a.[Id] = l.[AccountId]
WHERE a.[Code] = N'2110' AND l.[SupplierId] IS NULL
ORDER BY e.[EntryDate], e.[EntryNumber], l.[Id];
