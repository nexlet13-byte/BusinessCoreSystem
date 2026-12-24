-- 月次残高の測定用データ（60万伝票・120万仕訳明細・得意先5,000社・約5年分）を作る。
-- 使い方：空のデータベースに、マイグレーション FixedWidthDocumentNumbers まで適用（dotnet ef database update 20261222090330_FixedWidthDocumentNumbers）→
--   sqlcmd -I -f 65001 -t 0 でこのファイルを流す → マイグレーション AddMonthlyBalances を適用（移行時間の測定）。
-- 測定用の使い捨てのデータベースだけで使う（科目・得意先・伝票を直接入れる）。

SET NOCOUNT ON;
DECLARE @now datetime2 = SYSUTCDATETIME();
INSERT Accounts(Code,Name,Category,IsContra,IsSystem,DisplayOrder,CreatedBy,CreatedAt) VALUES ('1210','売掛金',1,0,1,1,'p',@now),('4110','売上',4,0,1,2,'p',@now);
DECLARE @recv int=(SELECT Id FROM Accounts WHERE Code='1210'), @rev int=(SELECT Id FROM Accounts WHERE Code='4110');
;WITH n AS (SELECT TOP 30 ROW_NUMBER() OVER(ORDER BY (SELECT 1)) i FROM sys.all_objects)
INSERT Employees(Code,Name,IsActive,CreatedBy,CreatedAt) SELECT 'E'+RIGHT('00'+CAST(i AS varchar),2),'担当'+CAST(i AS varchar),1,'p',@now FROM n;
DECLARE @emp1 int=(SELECT MIN(Id) FROM Employees);
;WITH n AS (SELECT TOP 5000 ROW_NUMBER() OVER(ORDER BY (SELECT 1)) i FROM sys.all_objects a CROSS JOIN sys.all_objects b)
INSERT Customers(Code,Name,Honorific,PaymentMonthOffset,PaymentDayValue,RevenueRecognitionBasis,IsActive,CreatedBy,CreatedAt,ClosingDayValues,ClosingType,PaymentDaysAfter,PaymentTerm,SettlementType,StaffEmployeeId)
SELECT 'C'+RIGHT('00000'+CAST(i AS varchar),5),'得意先'+CAST(i AS varchar),'御中',1,99,1,1,'p',@now,'[99]',1,0,1,1,@emp1+(i%30) FROM n;
-- 数字表（60万）
SELECT TOP 600000 ROW_NUMBER() OVER(ORDER BY (SELECT 1)) i INTO #n FROM sys.all_objects a CROSS JOIN sys.all_objects b CROSS JOIN sys.all_objects c;
DECLARE @c1 int=(SELECT MIN(Id) FROM Customers);
-- 仕訳 60万
INSERT JournalEntries(EntryNumber,EntryDate,Description,CreatedBy,CreatedAt,SourceType)
SELECT 'JE'+RIGHT('000000'+CAST(i AS varchar),6), DATEADD(day, i%1800, '2022-01-01'),'売上','p',@now,1 FROM #n;
INSERT JournalLines(JournalEntryId,[LineNo],AccountId,Debit,Credit,CustomerId)
SELECT e.Id,1,@recv,1000,0,@c1+(e.Id%5000) FROM JournalEntries e;
INSERT JournalLines(JournalEntryId,[LineNo],AccountId,Debit,Credit,CustomerId)
SELECT e.Id,2,@rev,0,1000,NULL FROM JournalEntries e;
-- 売上伝票 60万
INSERT SalesSlips(SlipNumber,CustomerId,BillingCustomerId,ShipmentDate,SalesDate,RecognitionBasis,Status,TaxUnit,TaxRounding,AmountRounding,AmountExcludingTax,TaxAmount,CreatedBy,CreatedAt,DeliveryDate,IssueDate,IsCashSale,StaffEmployeeId,JournalEntryId)
SELECT 'SL'+RIGHT('000000'+CAST(e.Id AS varchar),6), @c1+(e.Id%5000), @c1+(e.Id%5000), e.EntryDate, e.EntryDate,1,2,1,1,1,1000,100,'p',@now,e.EntryDate,e.EntryDate,0,@emp1+(e.Id%30),e.Id FROM JournalEntries e;
-- 受注 30万（受注残は約3%）
INSERT SalesOrders(OrderNumber,CustomerId,OrderDate,Status,CreatedBy,CreatedAt,AmountRounding,TaxRounding,TaxUnit,StaffEmployeeId)
SELECT TOP 300000 'SO'+RIGHT('000000'+CAST(i AS varchar),6), @c1+(i%5000), DATEADD(day,i%1800,'2022-01-01'), CASE WHEN i%33=0 THEN 1 WHEN i%101=0 THEN 2 ELSE 3 END,'p',@now,1,1,1,@emp1+(i%30) FROM #n;
-- 入金 20万
INSERT Receipts(ReceiptNumber,CustomerId,ReceiptDate,IsReversed,CreatedBy,CreatedAt,Total)
SELECT TOP 200000 'RC'+RIGHT('000000'+CAST(i AS varchar),6), @c1+(i%5000), DATEADD(day,i%1800,'2022-01-01'),0,'p',@now,1000 FROM #n;
-- 請求書 5000社×36か月
;WITH m AS (SELECT TOP 36 ROW_NUMBER() OVER(ORDER BY (SELECT 1)) k FROM sys.all_objects)
INSERT Invoices(InvoiceNumber,CustomerId,ClosingDate,DueDate,IsPerTransaction,Status,PreviousAmount,ReceiptAmount,SalesAmount,TaxAmount,TaxAdjustment,TaxBasis,CreatedBy,CreatedAt,MigrationReceipts,MigrationSales)
SELECT 'IV'+RIGHT('000000'+CAST(ROW_NUMBER() OVER(ORDER BY c.Id,m.k) AS varchar),6), c.Id, EOMONTH(DATEADD(month,m.k,'2022-12-01')), EOMONTH(DATEADD(month,m.k+1,'2022-12-01')),0,1,0,0,1000,100,0,1,'p',@now,0,0 FROM Customers c CROSS JOIN m;
UPDATE STATISTICS SalesSlips; UPDATE STATISTICS JournalLines; UPDATE STATISTICS Invoices; UPDATE STATISTICS SalesOrders; UPDATE STATISTICS Receipts;
SELECT 'slips',COUNT(*) FROM SalesSlips UNION ALL SELECT 'lines',COUNT(*) FROM JournalLines UNION ALL SELECT 'inv',COUNT(*) FROM Invoices UNION ALL SELECT 'orders',COUNT(*) FROM SalesOrders;

GO
SET NOCOUNT ON;
INSERT SalesSlipLines(SalesSlipId,[LineNo],OrderLineNo,ProductName,Unit,Quantity,UnitPrice,TaxCategory,Amount,NetAmount,Behavior,CategoryName,IsAmountOverridden,TaxDelta,BaseUnit,ConversionQuantity)
SELECT Id,1,1,N'商品',N'個',1,1000,1,1000,1000,1,N'通常',0,0,N'個',1 FROM SalesSlips;
INSERT SalesOrderLines(SalesOrderId,[LineNo],ProductName,Unit,Quantity,UnitPrice,TaxCategory,Amount,NetAmount,ShippedQuantity,Behavior,CategoryName,LostQuantity,IsAmountOverridden,BaseUnit,ConversionQuantity)
SELECT Id,1,N'商品',N'個',10,100,1,1000,1000,CASE WHEN Status=3 THEN 10 ELSE 0 END,1,N'通常',0,0,N'個',1 FROM SalesOrders;
UPDATE STATISTICS SalesSlipLines; UPDATE STATISTICS SalesOrderLines;
