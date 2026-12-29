-- 参照切れの確認。
-- このシステムは DB に外部キー制約を作らないので、データを手で直した後はこの SQL を実行する。
-- 1行も返らなければ、参照切れはない。返った行は、TableName の Id の行の ColumnName が、存在しない値を指している。
-- 関係を追加・削除したときは、この SQL も直す（結合テストで、モデルの関係と一致することを確認している）。
SELECT N'AllowanceOpeningBalances' AS TableName, N'CancelJournalEntryId' AS ColumnName, N'JournalEntries' AS ReferencedTable, x.[Id], x.[CancelJournalEntryId] AS MissingValue
FROM [AllowanceOpeningBalances] AS x
WHERE x.[CancelJournalEntryId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [JournalEntries] AS r WHERE r.[Id] = x.[CancelJournalEntryId])
UNION ALL
SELECT N'AllowanceOpeningBalances' AS TableName, N'JournalEntryId' AS ColumnName, N'JournalEntries' AS ReferencedTable, x.[Id], x.[JournalEntryId] AS MissingValue
FROM [AllowanceOpeningBalances] AS x
WHERE x.[JournalEntryId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [JournalEntries] AS r WHERE r.[Id] = x.[JournalEntryId])
UNION ALL
SELECT N'AllowanceProvisions' AS TableName, N'CancelJournalEntryId' AS ColumnName, N'JournalEntries' AS ReferencedTable, x.[Id], x.[CancelJournalEntryId] AS MissingValue
FROM [AllowanceProvisions] AS x
WHERE x.[CancelJournalEntryId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [JournalEntries] AS r WHERE r.[Id] = x.[CancelJournalEntryId])
UNION ALL
SELECT N'AllowanceProvisions' AS TableName, N'JournalEntryId' AS ColumnName, N'JournalEntries' AS ReferencedTable, x.[Id], x.[JournalEntryId] AS MissingValue
FROM [AllowanceProvisions] AS x
WHERE x.[JournalEntryId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [JournalEntries] AS r WHERE r.[Id] = x.[JournalEntryId])
UNION ALL
SELECT N'BankAccounts' AS TableName, N'BankBranchId' AS ColumnName, N'BankBranches' AS ReferencedTable, x.[Id], x.[BankBranchId] AS MissingValue
FROM [BankAccounts] AS x
WHERE x.[BankBranchId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [BankBranches] AS r WHERE r.[Id] = x.[BankBranchId])
UNION ALL
SELECT N'CompanyProfiles' AS TableName, N'SealImageId' AS ColumnName, N'SealImages' AS ReferencedTable, x.[Id], x.[SealImageId] AS MissingValue
FROM [CompanyProfiles] AS x
WHERE x.[SealImageId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [SealImages] AS r WHERE r.[Id] = x.[SealImageId])
UNION ALL
SELECT N'CompanyProfiles' AS TableName, N'DefaultWarehouseId' AS ColumnName, N'Warehouses' AS ReferencedTable, x.[Id], x.[DefaultWarehouseId] AS MissingValue
FROM [CompanyProfiles] AS x
WHERE x.[DefaultWarehouseId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Warehouses] AS r WHERE r.[Id] = x.[DefaultWarehouseId])
UNION ALL
SELECT N'Customers' AS TableName, N'BillingCustomerId' AS ColumnName, N'Customers' AS ReferencedTable, x.[Id], x.[BillingCustomerId] AS MissingValue
FROM [Customers] AS x
WHERE x.[BillingCustomerId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Customers] AS r WHERE r.[Id] = x.[BillingCustomerId])
UNION ALL
SELECT N'Customers' AS TableName, N'StaffEmployeeId' AS ColumnName, N'Employees' AS ReferencedTable, x.[Id], x.[StaffEmployeeId] AS MissingValue
FROM [Customers] AS x
WHERE x.[StaffEmployeeId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Employees] AS r WHERE r.[Id] = x.[StaffEmployeeId])
UNION ALL
SELECT N'DeliveryDestinations' AS TableName, N'CustomerId' AS ColumnName, N'Customers' AS ReferencedTable, x.[Id], x.[CustomerId] AS MissingValue
FROM [DeliveryDestinations] AS x
WHERE x.[CustomerId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Customers] AS r WHERE r.[Id] = x.[CustomerId])
UNION ALL
SELECT N'Employees' AS TableName, N'DepartmentId' AS ColumnName, N'Departments' AS ReferencedTable, x.[Id], x.[DepartmentId] AS MissingValue
FROM [Employees] AS x
WHERE x.[DepartmentId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Departments] AS r WHERE r.[Id] = x.[DepartmentId])
UNION ALL
SELECT N'Employees' AS TableName, N'SealImageId' AS ColumnName, N'SealImages' AS ReferencedTable, x.[Id], x.[SealImageId] AS MissingValue
FROM [Employees] AS x
WHERE x.[SealImageId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [SealImages] AS r WHERE r.[Id] = x.[SealImageId])
UNION ALL
SELECT N'Invoices' AS TableName, N'CancelJournalEntryId' AS ColumnName, N'JournalEntries' AS ReferencedTable, x.[Id], x.[CancelJournalEntryId] AS MissingValue
FROM [Invoices] AS x
WHERE x.[CancelJournalEntryId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [JournalEntries] AS r WHERE r.[Id] = x.[CancelJournalEntryId])
UNION ALL
SELECT N'Invoices' AS TableName, N'CustomerId' AS ColumnName, N'Customers' AS ReferencedTable, x.[Id], x.[CustomerId] AS MissingValue
FROM [Invoices] AS x
WHERE x.[CustomerId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Customers] AS r WHERE r.[Id] = x.[CustomerId])
UNION ALL
SELECT N'Invoices' AS TableName, N'JournalEntryId' AS ColumnName, N'JournalEntries' AS ReferencedTable, x.[Id], x.[JournalEntryId] AS MissingValue
FROM [Invoices] AS x
WHERE x.[JournalEntryId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [JournalEntries] AS r WHERE r.[Id] = x.[JournalEntryId])
UNION ALL
SELECT N'InventoryBalances' AS TableName, N'ProductId' AS ColumnName, N'Products' AS ReferencedTable, x.[Id], x.[ProductId] AS MissingValue
FROM [InventoryBalances] AS x
WHERE x.[ProductId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Products] AS r WHERE r.[Id] = x.[ProductId])
UNION ALL
SELECT N'InventoryBalances' AS TableName, N'WarehouseId' AS ColumnName, N'Warehouses' AS ReferencedTable, x.[Id], x.[WarehouseId] AS MissingValue
FROM [InventoryBalances] AS x
WHERE x.[WarehouseId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Warehouses] AS r WHERE r.[Id] = x.[WarehouseId])
UNION ALL
SELECT N'InventoryMovements' AS TableName, N'ProductId' AS ColumnName, N'Products' AS ReferencedTable, x.[Id], x.[ProductId] AS MissingValue
FROM [InventoryMovements] AS x
WHERE x.[ProductId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Products] AS r WHERE r.[Id] = x.[ProductId])
UNION ALL
SELECT N'InventoryMovements' AS TableName, N'WarehouseId' AS ColumnName, N'Warehouses' AS ReferencedTable, x.[Id], x.[WarehouseId] AS MissingValue
FROM [InventoryMovements] AS x
WHERE x.[WarehouseId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Warehouses] AS r WHERE r.[Id] = x.[WarehouseId])
UNION ALL
SELECT N'InventoryOpeningLines' AS TableName, N'InventoryOpeningId' AS ColumnName, N'InventoryOpenings' AS ReferencedTable, x.[Id], x.[InventoryOpeningId] AS MissingValue
FROM [InventoryOpeningLines] AS x
WHERE x.[InventoryOpeningId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [InventoryOpenings] AS r WHERE r.[Id] = x.[InventoryOpeningId])
UNION ALL
SELECT N'InventoryOpeningLines' AS TableName, N'ProductId' AS ColumnName, N'Products' AS ReferencedTable, x.[Id], x.[ProductId] AS MissingValue
FROM [InventoryOpeningLines] AS x
WHERE x.[ProductId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Products] AS r WHERE r.[Id] = x.[ProductId])
UNION ALL
SELECT N'InventoryOpenings' AS TableName, N'CancelJournalEntryId' AS ColumnName, N'JournalEntries' AS ReferencedTable, x.[Id], x.[CancelJournalEntryId] AS MissingValue
FROM [InventoryOpenings] AS x
WHERE x.[CancelJournalEntryId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [JournalEntries] AS r WHERE r.[Id] = x.[CancelJournalEntryId])
UNION ALL
SELECT N'InventoryOpenings' AS TableName, N'JournalEntryId' AS ColumnName, N'JournalEntries' AS ReferencedTable, x.[Id], x.[JournalEntryId] AS MissingValue
FROM [InventoryOpenings] AS x
WHERE x.[JournalEntryId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [JournalEntries] AS r WHERE r.[Id] = x.[JournalEntryId])
UNION ALL
SELECT N'InventoryOpenings' AS TableName, N'WarehouseId' AS ColumnName, N'Warehouses' AS ReferencedTable, x.[Id], x.[WarehouseId] AS MissingValue
FROM [InventoryOpenings] AS x
WHERE x.[WarehouseId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Warehouses] AS r WHERE r.[Id] = x.[WarehouseId])
UNION ALL
SELECT N'InvoiceTaxes' AS TableName, N'InvoiceId' AS ColumnName, N'Invoices' AS ReferencedTable, x.[Id], x.[InvoiceId] AS MissingValue
FROM [InvoiceTaxes] AS x
WHERE x.[InvoiceId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Invoices] AS r WHERE r.[Id] = x.[InvoiceId])
UNION ALL
SELECT N'JournalLines' AS TableName, N'AccountId' AS ColumnName, N'Accounts' AS ReferencedTable, x.[Id], x.[AccountId] AS MissingValue
FROM [JournalLines] AS x
WHERE x.[AccountId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Accounts] AS r WHERE r.[Id] = x.[AccountId])
UNION ALL
SELECT N'JournalLines' AS TableName, N'CustomerId' AS ColumnName, N'Customers' AS ReferencedTable, x.[Id], x.[CustomerId] AS MissingValue
FROM [JournalLines] AS x
WHERE x.[CustomerId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Customers] AS r WHERE r.[Id] = x.[CustomerId])
UNION ALL
SELECT N'JournalLines' AS TableName, N'SupplierId' AS ColumnName, N'Suppliers' AS ReferencedTable, x.[Id], x.[SupplierId] AS MissingValue
FROM [JournalLines] AS x
WHERE x.[SupplierId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Suppliers] AS r WHERE r.[Id] = x.[SupplierId])
UNION ALL
SELECT N'JournalLines' AS TableName, N'JournalEntryId' AS ColumnName, N'JournalEntries' AS ReferencedTable, x.[Id], x.[JournalEntryId] AS MissingValue
FROM [JournalLines] AS x
WHERE x.[JournalEntryId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [JournalEntries] AS r WHERE r.[Id] = x.[JournalEntryId])
UNION ALL
SELECT N'MonthlyBalances' AS TableName, N'AccountId' AS ColumnName, N'Accounts' AS ReferencedTable, x.[Id], x.[AccountId] AS MissingValue
FROM [MonthlyBalances] AS x
WHERE x.[AccountId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Accounts] AS r WHERE r.[Id] = x.[AccountId])
UNION ALL
SELECT N'OpeningBalances' AS TableName, N'CancelJournalEntryId' AS ColumnName, N'JournalEntries' AS ReferencedTable, x.[Id], x.[CancelJournalEntryId] AS MissingValue
FROM [OpeningBalances] AS x
WHERE x.[CancelJournalEntryId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [JournalEntries] AS r WHERE r.[Id] = x.[CancelJournalEntryId])
UNION ALL
SELECT N'OpeningBalances' AS TableName, N'CustomerId' AS ColumnName, N'Customers' AS ReferencedTable, x.[Id], x.[CustomerId] AS MissingValue
FROM [OpeningBalances] AS x
WHERE x.[CustomerId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Customers] AS r WHERE r.[Id] = x.[CustomerId])
UNION ALL
SELECT N'OpeningBalances' AS TableName, N'JournalEntryId' AS ColumnName, N'JournalEntries' AS ReferencedTable, x.[Id], x.[JournalEntryId] AS MissingValue
FROM [OpeningBalances] AS x
WHERE x.[JournalEntryId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [JournalEntries] AS r WHERE r.[Id] = x.[JournalEntryId])
UNION ALL
SELECT N'ProductUnits' AS TableName, N'ProductId' AS ColumnName, N'Products' AS ReferencedTable, x.[Id], x.[ProductId] AS MissingValue
FROM [ProductUnits] AS x
WHERE x.[ProductId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Products] AS r WHERE r.[Id] = x.[ProductId])
UNION ALL
SELECT N'ProductUnits' AS TableName, N'UnitId' AS ColumnName, N'Units' AS ReferencedTable, x.[Id], x.[UnitId] AS MissingValue
FROM [ProductUnits] AS x
WHERE x.[UnitId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Units] AS r WHERE r.[Id] = x.[UnitId])
UNION ALL
SELECT N'DepartmentAccessRules' AS TableName, N'DepartmentId' AS ColumnName, N'Departments' AS ReferencedTable, x.[Id], x.[DepartmentId] AS MissingValue
FROM [DepartmentAccessRules] AS x
WHERE x.[DepartmentId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Departments] AS r WHERE r.[Id] = x.[DepartmentId])
UNION ALL
SELECT N'EmployeeAccessRules' AS TableName, N'EmployeeId' AS ColumnName, N'Employees' AS ReferencedTable, x.[Id], x.[EmployeeId] AS MissingValue
FROM [EmployeeAccessRules] AS x
WHERE x.[EmployeeId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Employees] AS r WHERE r.[Id] = x.[EmployeeId])
UNION ALL
SELECT N'ApiClientAccessRules' AS TableName, N'ApiClientId' AS ColumnName, N'ApiClients' AS ReferencedTable, x.[Id], x.[ApiClientId] AS MissingValue
FROM [ApiClientAccessRules] AS x
WHERE x.[ApiClientId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [ApiClients] AS r WHERE r.[Id] = x.[ApiClientId])
UNION ALL
SELECT N'Products' AS TableName, N'UnitId' AS ColumnName, N'Units' AS ReferencedTable, x.[Id], x.[UnitId] AS MissingValue
FROM [Products] AS x
WHERE x.[UnitId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Units] AS r WHERE r.[Id] = x.[UnitId])
UNION ALL
SELECT N'PurchaseOrderLines' AS TableName, N'ProductId' AS ColumnName, N'Products' AS ReferencedTable, x.[Id], x.[ProductId] AS MissingValue
FROM [PurchaseOrderLines] AS x
WHERE x.[ProductId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Products] AS r WHERE r.[Id] = x.[ProductId])
UNION ALL
SELECT N'PurchaseOrderLines' AS TableName, N'PurchaseOrderId' AS ColumnName, N'PurchaseOrders' AS ReferencedTable, x.[Id], x.[PurchaseOrderId] AS MissingValue
FROM [PurchaseOrderLines] AS x
WHERE x.[PurchaseOrderId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [PurchaseOrders] AS r WHERE r.[Id] = x.[PurchaseOrderId])
UNION ALL
SELECT N'PurchaseOrders' AS TableName, N'SupplierId' AS ColumnName, N'Suppliers' AS ReferencedTable, x.[Id], x.[SupplierId] AS MissingValue
FROM [PurchaseOrders] AS x
WHERE x.[SupplierId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Suppliers] AS r WHERE r.[Id] = x.[SupplierId])
UNION ALL
SELECT N'PurchaseOrders' AS TableName, N'WarehouseId' AS ColumnName, N'Warehouses' AS ReferencedTable, x.[Id], x.[WarehouseId] AS MissingValue
FROM [PurchaseOrders] AS x
WHERE x.[WarehouseId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Warehouses] AS r WHERE r.[Id] = x.[WarehouseId])
UNION ALL
SELECT N'PurchaseReturnLines' AS TableName, N'ProductId' AS ColumnName, N'Products' AS ReferencedTable, x.[Id], x.[ProductId] AS MissingValue
FROM [PurchaseReturnLines] AS x
WHERE x.[ProductId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Products] AS r WHERE r.[Id] = x.[ProductId])
UNION ALL
SELECT N'PurchaseReturnLines' AS TableName, N'PurchaseReturnId' AS ColumnName, N'PurchaseReturns' AS ReferencedTable, x.[Id], x.[PurchaseReturnId] AS MissingValue
FROM [PurchaseReturnLines] AS x
WHERE x.[PurchaseReturnId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [PurchaseReturns] AS r WHERE r.[Id] = x.[PurchaseReturnId])
UNION ALL
SELECT N'PurchaseReturns' AS TableName, N'CancelJournalEntryId' AS ColumnName, N'JournalEntries' AS ReferencedTable, x.[Id], x.[CancelJournalEntryId] AS MissingValue
FROM [PurchaseReturns] AS x
WHERE x.[CancelJournalEntryId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [JournalEntries] AS r WHERE r.[Id] = x.[CancelJournalEntryId])
UNION ALL
SELECT N'PurchaseReturns' AS TableName, N'JournalEntryId' AS ColumnName, N'JournalEntries' AS ReferencedTable, x.[Id], x.[JournalEntryId] AS MissingValue
FROM [PurchaseReturns] AS x
WHERE x.[JournalEntryId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [JournalEntries] AS r WHERE r.[Id] = x.[JournalEntryId])
UNION ALL
SELECT N'PurchaseReturns' AS TableName, N'SupplierId' AS ColumnName, N'Suppliers' AS ReferencedTable, x.[Id], x.[SupplierId] AS MissingValue
FROM [PurchaseReturns] AS x
WHERE x.[SupplierId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Suppliers] AS r WHERE r.[Id] = x.[SupplierId])
UNION ALL
SELECT N'PurchaseReturns' AS TableName, N'SupplierInvoiceId' AS ColumnName, N'SupplierInvoices' AS ReferencedTable, x.[Id], x.[SupplierInvoiceId] AS MissingValue
FROM [PurchaseReturns] AS x
WHERE x.[SupplierInvoiceId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [SupplierInvoices] AS r WHERE r.[Id] = x.[SupplierInvoiceId])
UNION ALL
SELECT N'PurchaseReturns' AS TableName, N'WarehouseId' AS ColumnName, N'Warehouses' AS ReferencedTable, x.[Id], x.[WarehouseId] AS MissingValue
FROM [PurchaseReturns] AS x
WHERE x.[WarehouseId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Warehouses] AS r WHERE r.[Id] = x.[WarehouseId])
UNION ALL
SELECT N'ReceiptLines' AS TableName, N'BankAccountId' AS ColumnName, N'BankAccounts' AS ReferencedTable, x.[Id], x.[BankAccountId] AS MissingValue
FROM [ReceiptLines] AS x
WHERE x.[BankAccountId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [BankAccounts] AS r WHERE r.[Id] = x.[BankAccountId])
UNION ALL
SELECT N'ReceiptLines' AS TableName, N'SupplierId' AS ColumnName, N'Suppliers' AS ReferencedTable, x.[Id], x.[SupplierId] AS MissingValue
FROM [ReceiptLines] AS x
WHERE x.[SupplierId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Suppliers] AS r WHERE r.[Id] = x.[SupplierId])
UNION ALL
SELECT N'ReceiptLines' AS TableName, N'ReceiptId' AS ColumnName, N'Receipts' AS ReferencedTable, x.[Id], x.[ReceiptId] AS MissingValue
FROM [ReceiptLines] AS x
WHERE x.[ReceiptId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Receipts] AS r WHERE r.[Id] = x.[ReceiptId])
UNION ALL
SELECT N'Receipts' AS TableName, N'CustomerId' AS ColumnName, N'Customers' AS ReferencedTable, x.[Id], x.[CustomerId] AS MissingValue
FROM [Receipts] AS x
WHERE x.[CustomerId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Customers] AS r WHERE r.[Id] = x.[CustomerId])
UNION ALL
SELECT N'Receipts' AS TableName, N'InvoiceId' AS ColumnName, N'Invoices' AS ReferencedTable, x.[Id], x.[InvoiceId] AS MissingValue
FROM [Receipts] AS x
WHERE x.[InvoiceId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Invoices] AS r WHERE r.[Id] = x.[InvoiceId])
UNION ALL
SELECT N'Receipts' AS TableName, N'JournalEntryId' AS ColumnName, N'JournalEntries' AS ReferencedTable, x.[Id], x.[JournalEntryId] AS MissingValue
FROM [Receipts] AS x
WHERE x.[JournalEntryId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [JournalEntries] AS r WHERE r.[Id] = x.[JournalEntryId])
UNION ALL
SELECT N'Receipts' AS TableName, N'ReversalOfId' AS ColumnName, N'Receipts' AS ReferencedTable, x.[Id], x.[ReversalOfId] AS MissingValue
FROM [Receipts] AS x
WHERE x.[ReversalOfId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Receipts] AS r WHERE r.[Id] = x.[ReversalOfId])
UNION ALL
SELECT N'Receipts' AS TableName, N'SalesSlipId' AS ColumnName, N'SalesSlips' AS ReferencedTable, x.[Id], x.[SalesSlipId] AS MissingValue
FROM [Receipts] AS x
WHERE x.[SalesSlipId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [SalesSlips] AS r WHERE r.[Id] = x.[SalesSlipId])
UNION ALL
SELECT N'ReceivingLines' AS TableName, N'ProductId' AS ColumnName, N'Products' AS ReferencedTable, x.[Id], x.[ProductId] AS MissingValue
FROM [ReceivingLines] AS x
WHERE x.[ProductId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Products] AS r WHERE r.[Id] = x.[ProductId])
UNION ALL
SELECT N'ReceivingLines' AS TableName, N'PurchaseOrderLineId' AS ColumnName, N'PurchaseOrderLines' AS ReferencedTable, x.[Id], x.[PurchaseOrderLineId] AS MissingValue
FROM [ReceivingLines] AS x
WHERE x.[PurchaseOrderLineId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [PurchaseOrderLines] AS r WHERE r.[Id] = x.[PurchaseOrderLineId])
UNION ALL
SELECT N'ReceivingLines' AS TableName, N'ReceivingId' AS ColumnName, N'Receivings' AS ReferencedTable, x.[Id], x.[ReceivingId] AS MissingValue
FROM [ReceivingLines] AS x
WHERE x.[ReceivingId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Receivings] AS r WHERE r.[Id] = x.[ReceivingId])
UNION ALL
SELECT N'Receivings' AS TableName, N'CancelJournalEntryId' AS ColumnName, N'JournalEntries' AS ReferencedTable, x.[Id], x.[CancelJournalEntryId] AS MissingValue
FROM [Receivings] AS x
WHERE x.[CancelJournalEntryId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [JournalEntries] AS r WHERE r.[Id] = x.[CancelJournalEntryId])
UNION ALL
SELECT N'Receivings' AS TableName, N'JournalEntryId' AS ColumnName, N'JournalEntries' AS ReferencedTable, x.[Id], x.[JournalEntryId] AS MissingValue
FROM [Receivings] AS x
WHERE x.[JournalEntryId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [JournalEntries] AS r WHERE r.[Id] = x.[JournalEntryId])
UNION ALL
SELECT N'Receivings' AS TableName, N'SupplierId' AS ColumnName, N'Suppliers' AS ReferencedTable, x.[Id], x.[SupplierId] AS MissingValue
FROM [Receivings] AS x
WHERE x.[SupplierId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Suppliers] AS r WHERE r.[Id] = x.[SupplierId])
UNION ALL
SELECT N'Receivings' AS TableName, N'SupplierInvoiceId' AS ColumnName, N'SupplierInvoices' AS ReferencedTable, x.[Id], x.[SupplierInvoiceId] AS MissingValue
FROM [Receivings] AS x
WHERE x.[SupplierInvoiceId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [SupplierInvoices] AS r WHERE r.[Id] = x.[SupplierInvoiceId])
UNION ALL
SELECT N'Receivings' AS TableName, N'WarehouseId' AS ColumnName, N'Warehouses' AS ReferencedTable, x.[Id], x.[WarehouseId] AS MissingValue
FROM [Receivings] AS x
WHERE x.[WarehouseId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Warehouses] AS r WHERE r.[Id] = x.[WarehouseId])
UNION ALL
SELECT N'SalesOrderLines' AS TableName, N'ProductId' AS ColumnName, N'Products' AS ReferencedTable, x.[Id], x.[ProductId] AS MissingValue
FROM [SalesOrderLines] AS x
WHERE x.[ProductId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Products] AS r WHERE r.[Id] = x.[ProductId])
UNION ALL
SELECT N'SalesOrderLines' AS TableName, N'SalesOrderId' AS ColumnName, N'SalesOrders' AS ReferencedTable, x.[Id], x.[SalesOrderId] AS MissingValue
FROM [SalesOrderLines] AS x
WHERE x.[SalesOrderId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [SalesOrders] AS r WHERE r.[Id] = x.[SalesOrderId])
UNION ALL
SELECT N'SalesOrders' AS TableName, N'CustomerId' AS ColumnName, N'Customers' AS ReferencedTable, x.[Id], x.[CustomerId] AS MissingValue
FROM [SalesOrders] AS x
WHERE x.[CustomerId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Customers] AS r WHERE r.[Id] = x.[CustomerId])
UNION ALL
SELECT N'SalesOrders' AS TableName, N'DeliveryDestinationId' AS ColumnName, N'DeliveryDestinations' AS ReferencedTable, x.[Id], x.[DeliveryDestinationId] AS MissingValue
FROM [SalesOrders] AS x
WHERE x.[DeliveryDestinationId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [DeliveryDestinations] AS r WHERE r.[Id] = x.[DeliveryDestinationId])
UNION ALL
SELECT N'SalesOrders' AS TableName, N'DepartmentId' AS ColumnName, N'Departments' AS ReferencedTable, x.[Id], x.[DepartmentId] AS MissingValue
FROM [SalesOrders] AS x
WHERE x.[DepartmentId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Departments] AS r WHERE r.[Id] = x.[DepartmentId])
UNION ALL
SELECT N'SalesOrders' AS TableName, N'StaffEmployeeId' AS ColumnName, N'Employees' AS ReferencedTable, x.[Id], x.[StaffEmployeeId] AS MissingValue
FROM [SalesOrders] AS x
WHERE x.[StaffEmployeeId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Employees] AS r WHERE r.[Id] = x.[StaffEmployeeId])
UNION ALL
SELECT N'SalesOrders' AS TableName, N'WarehouseId' AS ColumnName, N'Warehouses' AS ReferencedTable, x.[Id], x.[WarehouseId] AS MissingValue
FROM [SalesOrders] AS x
WHERE x.[WarehouseId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Warehouses] AS r WHERE r.[Id] = x.[WarehouseId])
UNION ALL
SELECT N'SalesOrderTaxAdjustments' AS TableName, N'SalesOrderId' AS ColumnName, N'SalesOrders' AS ReferencedTable, x.[Id], x.[SalesOrderId] AS MissingValue
FROM [SalesOrderTaxAdjustments] AS x
WHERE x.[SalesOrderId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [SalesOrders] AS r WHERE r.[Id] = x.[SalesOrderId])
UNION ALL
SELECT N'SalesSlipLines' AS TableName, N'ProductId' AS ColumnName, N'Products' AS ReferencedTable, x.[Id], x.[ProductId] AS MissingValue
FROM [SalesSlipLines] AS x
WHERE x.[ProductId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Products] AS r WHERE r.[Id] = x.[ProductId])
UNION ALL
SELECT N'SalesSlipLines' AS TableName, N'SalesSlipId' AS ColumnName, N'SalesSlips' AS ReferencedTable, x.[Id], x.[SalesSlipId] AS MissingValue
FROM [SalesSlipLines] AS x
WHERE x.[SalesSlipId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [SalesSlips] AS r WHERE r.[Id] = x.[SalesSlipId])
UNION ALL
SELECT N'SalesSlips' AS TableName, N'BillingCustomerId' AS ColumnName, N'Customers' AS ReferencedTable, x.[Id], x.[BillingCustomerId] AS MissingValue
FROM [SalesSlips] AS x
WHERE x.[BillingCustomerId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Customers] AS r WHERE r.[Id] = x.[BillingCustomerId])
UNION ALL
SELECT N'SalesSlips' AS TableName, N'CorrectionOfId' AS ColumnName, N'SalesSlips' AS ReferencedTable, x.[Id], x.[CorrectionOfId] AS MissingValue
FROM [SalesSlips] AS x
WHERE x.[CorrectionOfId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [SalesSlips] AS r WHERE r.[Id] = x.[CorrectionOfId])
UNION ALL
SELECT N'SalesSlips' AS TableName, N'CostJournalEntryId' AS ColumnName, N'JournalEntries' AS ReferencedTable, x.[Id], x.[CostJournalEntryId] AS MissingValue
FROM [SalesSlips] AS x
WHERE x.[CostJournalEntryId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [JournalEntries] AS r WHERE r.[Id] = x.[CostJournalEntryId])
UNION ALL
SELECT N'SalesSlips' AS TableName, N'CustomerId' AS ColumnName, N'Customers' AS ReferencedTable, x.[Id], x.[CustomerId] AS MissingValue
FROM [SalesSlips] AS x
WHERE x.[CustomerId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Customers] AS r WHERE r.[Id] = x.[CustomerId])
UNION ALL
SELECT N'SalesSlips' AS TableName, N'DepartmentId' AS ColumnName, N'Departments' AS ReferencedTable, x.[Id], x.[DepartmentId] AS MissingValue
FROM [SalesSlips] AS x
WHERE x.[DepartmentId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Departments] AS r WHERE r.[Id] = x.[DepartmentId])
UNION ALL
SELECT N'SalesSlips' AS TableName, N'InvoiceId' AS ColumnName, N'Invoices' AS ReferencedTable, x.[Id], x.[InvoiceId] AS MissingValue
FROM [SalesSlips] AS x
WHERE x.[InvoiceId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Invoices] AS r WHERE r.[Id] = x.[InvoiceId])
UNION ALL
SELECT N'SalesSlips' AS TableName, N'JournalEntryId' AS ColumnName, N'JournalEntries' AS ReferencedTable, x.[Id], x.[JournalEntryId] AS MissingValue
FROM [SalesSlips] AS x
WHERE x.[JournalEntryId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [JournalEntries] AS r WHERE r.[Id] = x.[JournalEntryId])
UNION ALL
SELECT N'SalesSlips' AS TableName, N'ReversalOfId' AS ColumnName, N'SalesSlips' AS ReferencedTable, x.[Id], x.[ReversalOfId] AS MissingValue
FROM [SalesSlips] AS x
WHERE x.[ReversalOfId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [SalesSlips] AS r WHERE r.[Id] = x.[ReversalOfId])
UNION ALL
SELECT N'SalesSlips' AS TableName, N'SalesOrderId' AS ColumnName, N'SalesOrders' AS ReferencedTable, x.[Id], x.[SalesOrderId] AS MissingValue
FROM [SalesSlips] AS x
WHERE x.[SalesOrderId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [SalesOrders] AS r WHERE r.[Id] = x.[SalesOrderId])
UNION ALL
SELECT N'SalesSlips' AS TableName, N'StaffEmployeeId' AS ColumnName, N'Employees' AS ReferencedTable, x.[Id], x.[StaffEmployeeId] AS MissingValue
FROM [SalesSlips] AS x
WHERE x.[StaffEmployeeId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Employees] AS r WHERE r.[Id] = x.[StaffEmployeeId])
UNION ALL
SELECT N'SalesSlips' AS TableName, N'WarehouseId' AS ColumnName, N'Warehouses' AS ReferencedTable, x.[Id], x.[WarehouseId] AS MissingValue
FROM [SalesSlips] AS x
WHERE x.[WarehouseId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Warehouses] AS r WHERE r.[Id] = x.[WarehouseId])
UNION ALL
SELECT N'SalesSlipTaxes' AS TableName, N'SalesSlipId' AS ColumnName, N'SalesSlips' AS ReferencedTable, x.[Id], x.[SalesSlipId] AS MissingValue
FROM [SalesSlipTaxes] AS x
WHERE x.[SalesSlipId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [SalesSlips] AS r WHERE r.[Id] = x.[SalesSlipId])
UNION ALL
SELECT N'SupplierInvoiceLines' AS TableName, N'AccountId' AS ColumnName, N'Accounts' AS ReferencedTable, x.[Id], x.[AccountId] AS MissingValue
FROM [SupplierInvoiceLines] AS x
WHERE x.[AccountId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Accounts] AS r WHERE r.[Id] = x.[AccountId])
UNION ALL
SELECT N'SupplierInvoiceLines' AS TableName, N'ProductId' AS ColumnName, N'Products' AS ReferencedTable, x.[Id], x.[ProductId] AS MissingValue
FROM [SupplierInvoiceLines] AS x
WHERE x.[ProductId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Products] AS r WHERE r.[Id] = x.[ProductId])
UNION ALL
SELECT N'SupplierInvoiceLines' AS TableName, N'PurchaseReturnLineId' AS ColumnName, N'PurchaseReturnLines' AS ReferencedTable, x.[Id], x.[PurchaseReturnLineId] AS MissingValue
FROM [SupplierInvoiceLines] AS x
WHERE x.[PurchaseReturnLineId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [PurchaseReturnLines] AS r WHERE r.[Id] = x.[PurchaseReturnLineId])
UNION ALL
SELECT N'SupplierInvoiceLines' AS TableName, N'ReceivingLineId' AS ColumnName, N'ReceivingLines' AS ReferencedTable, x.[Id], x.[ReceivingLineId] AS MissingValue
FROM [SupplierInvoiceLines] AS x
WHERE x.[ReceivingLineId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [ReceivingLines] AS r WHERE r.[Id] = x.[ReceivingLineId])
UNION ALL
SELECT N'SupplierInvoiceLines' AS TableName, N'SupplierInvoiceId' AS ColumnName, N'SupplierInvoices' AS ReferencedTable, x.[Id], x.[SupplierInvoiceId] AS MissingValue
FROM [SupplierInvoiceLines] AS x
WHERE x.[SupplierInvoiceId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [SupplierInvoices] AS r WHERE r.[Id] = x.[SupplierInvoiceId])
UNION ALL
SELECT N'SupplierInvoiceTaxes' AS TableName, N'SupplierInvoiceId' AS ColumnName, N'SupplierInvoices' AS ReferencedTable, x.[Id], x.[SupplierInvoiceId] AS MissingValue
FROM [SupplierInvoiceTaxes] AS x
WHERE x.[SupplierInvoiceId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [SupplierInvoices] AS r WHERE r.[Id] = x.[SupplierInvoiceId])
UNION ALL
SELECT N'SupplierInvoices' AS TableName, N'CancelJournalEntryId' AS ColumnName, N'JournalEntries' AS ReferencedTable, x.[Id], x.[CancelJournalEntryId] AS MissingValue
FROM [SupplierInvoices] AS x
WHERE x.[CancelJournalEntryId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [JournalEntries] AS r WHERE r.[Id] = x.[CancelJournalEntryId])
UNION ALL
SELECT N'SupplierInvoices' AS TableName, N'JournalEntryId' AS ColumnName, N'JournalEntries' AS ReferencedTable, x.[Id], x.[JournalEntryId] AS MissingValue
FROM [SupplierInvoices] AS x
WHERE x.[JournalEntryId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [JournalEntries] AS r WHERE r.[Id] = x.[JournalEntryId])
UNION ALL
SELECT N'SupplierInvoices' AS TableName, N'SupplierId' AS ColumnName, N'Suppliers' AS ReferencedTable, x.[Id], x.[SupplierId] AS MissingValue
FROM [SupplierInvoices] AS x
WHERE x.[SupplierId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Suppliers] AS r WHERE r.[Id] = x.[SupplierId])
UNION ALL
SELECT N'UnmatchedReceipts' AS TableName, N'BankAccountId' AS ColumnName, N'BankAccounts' AS ReferencedTable, x.[Id], x.[BankAccountId] AS MissingValue
FROM [UnmatchedReceipts] AS x
WHERE x.[BankAccountId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [BankAccounts] AS r WHERE r.[Id] = x.[BankAccountId])
UNION ALL
SELECT N'UnmatchedReceipts' AS TableName, N'CandidateCustomerId' AS ColumnName, N'Customers' AS ReferencedTable, x.[Id], x.[CandidateCustomerId] AS MissingValue
FROM [UnmatchedReceipts] AS x
WHERE x.[CandidateCustomerId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Customers] AS r WHERE r.[Id] = x.[CandidateCustomerId])
UNION ALL
SELECT N'UnmatchedReceipts' AS TableName, N'ReceiptId' AS ColumnName, N'Receipts' AS ReferencedTable, x.[Id], x.[ReceiptId] AS MissingValue
FROM [UnmatchedReceipts] AS x
WHERE x.[ReceiptId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Receipts] AS r WHERE r.[Id] = x.[ReceiptId])
UNION ALL
SELECT N'CustomerPayerAliases' AS TableName, N'CustomerId' AS ColumnName, N'Customers' AS ReferencedTable, x.[Id], x.[CustomerId] AS MissingValue
FROM [CustomerPayerAliases] AS x
WHERE x.[CustomerId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [Customers] AS r WHERE r.[Id] = x.[CustomerId])
UNION ALL
SELECT N'PayrollPostings' AS TableName, N'CancelEmployerJournalEntryId' AS ColumnName, N'JournalEntries' AS ReferencedTable, x.[Id], x.[CancelEmployerJournalEntryId] AS MissingValue
FROM [PayrollPostings] AS x
WHERE x.[CancelEmployerJournalEntryId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [JournalEntries] AS r WHERE r.[Id] = x.[CancelEmployerJournalEntryId])
UNION ALL
SELECT N'PayrollPostings' AS TableName, N'CancelJournalEntryId' AS ColumnName, N'JournalEntries' AS ReferencedTable, x.[Id], x.[CancelJournalEntryId] AS MissingValue
FROM [PayrollPostings] AS x
WHERE x.[CancelJournalEntryId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [JournalEntries] AS r WHERE r.[Id] = x.[CancelJournalEntryId])
UNION ALL
SELECT N'PayrollPostings' AS TableName, N'EmployerJournalEntryId' AS ColumnName, N'JournalEntries' AS ReferencedTable, x.[Id], x.[EmployerJournalEntryId] AS MissingValue
FROM [PayrollPostings] AS x
WHERE x.[EmployerJournalEntryId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [JournalEntries] AS r WHERE r.[Id] = x.[EmployerJournalEntryId])
UNION ALL
SELECT N'PayrollPostings' AS TableName, N'JournalEntryId' AS ColumnName, N'JournalEntries' AS ReferencedTable, x.[Id], x.[JournalEntryId] AS MissingValue
FROM [PayrollPostings] AS x
WHERE x.[JournalEntryId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [JournalEntries] AS r WHERE r.[Id] = x.[JournalEntryId]);
