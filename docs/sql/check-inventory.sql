-- 在庫の照合（受払の合計と在庫の突き合わせ）。
-- 在庫（InventoryBalances）は、受払（InventoryMovements）の数量・金額を足し上げた集計。SQL で直接直したときや、障害のあとはこの SQL を実行する。
-- 1行も返らなければ、すべての（商品・倉庫・ロット）で、在庫は受払の合計と一致している（在庫の行がなくて受払の合計が0の組は、一致とみなす）。
-- 返った行は、BalanceQuantity/BalanceAmount（在庫の値）と MovementQuantity/MovementAmount（受払の合計）が食い違う。
WITH m AS (
    SELECT [ProductId], [WarehouseId], [LotId], SUM([Quantity]) AS [Quantity], SUM([Amount]) AS [Amount]
    FROM [InventoryMovements]
    GROUP BY [ProductId], [WarehouseId], [LotId]
)
SELECT COALESCE(b.[ProductId], m.[ProductId]) AS [ProductId], COALESCE(b.[WarehouseId], m.[WarehouseId]) AS [WarehouseId], COALESCE(b.[LotId], m.[LotId]) AS [LotId],
       ISNULL(b.[Quantity], 0) AS [BalanceQuantity], ISNULL(b.[Amount], 0) AS [BalanceAmount],
       ISNULL(m.[Quantity], 0) AS [MovementQuantity], ISNULL(m.[Amount], 0) AS [MovementAmount]
FROM [InventoryBalances] b
FULL OUTER JOIN m ON m.[ProductId] = b.[ProductId] AND m.[WarehouseId] = b.[WarehouseId] AND m.[LotId] = b.[LotId]
WHERE ISNULL(b.[Quantity], 0) <> ISNULL(m.[Quantity], 0) OR ISNULL(b.[Amount], 0) <> ISNULL(m.[Amount], 0);
