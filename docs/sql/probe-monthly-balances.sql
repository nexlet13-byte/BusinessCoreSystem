-- 月次残高の測定。旧（仕訳を足し上げる）と新（月次残高を使う）の問い合わせを、SET STATISTICS IO つきで流して、読むページ数を比べる。
-- generate-probe-data.sql で作ったデータベースに、sqlcmd -I で流す。アプリ（EF）が作る SQL を同じ形に手で書いたもの。
SET NOCOUNT ON; SET STATISTICS IO ON;
DECLARE @recv int=(SELECT Id FROM Accounts WHERE Code='1210');
PRINT '### old carried (mid)';
SELECT l.CustomerId, SUM(l.Debit-l.Credit) FROM JournalEntries e JOIN JournalLines l ON l.JournalEntryId=e.Id WHERE e.EntryDate < '2025-07-16' AND l.AccountId=@recv AND l.CustomerId IS NOT NULL GROUP BY l.CustomerId;
PRINT '### new carried (mid)';
SELECT CustomerId, SUM(Amt) FROM (
 SELECT b.CustomerId, b.Debit-b.Credit AS Amt FROM MonthlyBalances b WHERE b.AccountId=@recv AND b.CustomerId<>0 AND b.MonthStart < '2025-07-01'
 UNION ALL
 SELECT l.CustomerId, l.Debit-l.Credit FROM JournalEntries e JOIN JournalLines l ON l.JournalEntryId=e.Id WHERE e.EntryDate >= '2025-07-01' AND e.EntryDate < '2025-07-16' AND l.AccountId=@recv AND l.CustomerId IS NOT NULL) t GROUP BY CustomerId;
PRINT '### old trial sums (3)';
SELECT l.AccountId, SUM(l.Debit), SUM(l.Credit) FROM JournalEntries e JOIN JournalLines l ON l.JournalEntryId=e.Id WHERE e.EntryDate < '2026-01-01' GROUP BY l.AccountId;
SELECT l.AccountId, SUM(l.Debit), SUM(l.Credit) FROM JournalEntries e JOIN JournalLines l ON l.JournalEntryId=e.Id WHERE e.EntryDate >= '2026-01-01' AND e.EntryDate < '2026-04-01' GROUP BY l.AccountId;
PRINT '### new trial sums';
SELECT AccountId, SUM(Debit), SUM(Credit) FROM MonthlyBalances WHERE MonthStart < '2026-01-01' GROUP BY AccountId;
SELECT AccountId, SUM(Debit), SUM(Credit) FROM MonthlyBalances WHERE MonthStart >= '2026-01-01' AND MonthStart < '2026-04-01' GROUP BY AccountId;
