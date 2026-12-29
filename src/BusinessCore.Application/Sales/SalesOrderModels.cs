using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Application.Sales;

/// <summary>受注一覧の検索条件。受注番号は部分一致、得意先コードは完全一致。</summary>
/// <param name="OrderNumber">受注番号（部分一致）。</param>
/// <param name="CustomerCode">得意先コード（完全一致）。</param>
/// <param name="Status">状態。</param>
/// <param name="From">受注日の開始。</param>
/// <param name="To">受注日の終了。</param>
/// <param name="Page">ページ番号。</param>
/// <param name="DeliveryName">納入先名。</param>
public sealed record SalesOrderSearch(
    string? OrderNumber = null, string? CustomerCode = null, SalesOrderStatus? Status = null,
    DateOnly? From = null, DateOnly? To = null, int Page = 1, string? DeliveryName = null);

/// <summary>受注一覧の1行。</summary>
/// <param name="Id">受注の Id。</param>
/// <param name="OrderNumber">受注番号。</param>
/// <param name="OrderDate">受注日。</param>
/// <param name="RequestedDeliveryDate">希望納期。</param>
/// <param name="CustomerName">得意先名。</param>
/// <param name="AmountExcludingTax">税抜の合計。</param>
/// <param name="Status">状態。</param>
/// <param name="DeliveryName">納入先名。</param>
public sealed record SalesOrderListItem(
    int Id, string OrderNumber, DateOnly OrderDate, DateOnly? RequestedDeliveryDate,
    string CustomerName, decimal AmountExcludingTax, SalesOrderStatus Status, string? DeliveryName);

/// <summary>受注詳細の明細の1行。</summary>
/// <param name="LineNo">行番号。</param>
/// <param name="ProductCode">商品コード。</param>
/// <param name="ProductName">品名。</param>
/// <param name="Unit">単位。</param>
/// <param name="Quantity">数量。</param>
/// <param name="UnitPrice">単価。</param>
/// <param name="TaxCategory">税区分。</param>
/// <param name="Amount">金額。</param>
/// <param name="ShippedQuantity">出荷済の数量（基準単位）。</param>
/// <param name="RemainingQuantity">受注残（基準単位）。</param>
/// <param name="CategoryName">区分の名称。</param>
/// <param name="LostQuantity">失注の数量（基準単位）。</param>
/// <param name="BaseUnit">基準単位。</param>
/// <param name="ConversionQuantity">換算数量。</param>
/// <param name="IsTaxInclusive">単価・金額が税込か（false は税抜）。</param>
public sealed record SalesOrderLineDetail(
    int LineNo, string ProductCode, string ProductName, string Unit, decimal Quantity, decimal UnitPrice,
    TaxCategory TaxCategory, decimal Amount, decimal ShippedQuantity, decimal RemainingQuantity,
    string CategoryName, decimal LostQuantity, string BaseUnit, decimal ConversionQuantity, bool IsTaxInclusive);

/// <summary>受注の詳細。</summary>
/// <param name="Id">受注の Id。</param>
/// <param name="OrderNumber">受注番号。</param>
/// <param name="OrderDate">受注日。</param>
/// <param name="RequestedDeliveryDate">希望納期。</param>
/// <param name="CustomerCode">得意先コード。</param>
/// <param name="CustomerName">得意先名。</param>
/// <param name="StaffName">担当者名。</param>
/// <param name="DepartmentName">担当部署名。</param>
/// <param name="Note">備考。</param>
/// <param name="Status">状態。</param>
/// <param name="CanModify">変更・取消ができるか。</param>
/// <param name="BillingCustomerName">請求先名（別の得意先の場合）。</param>
/// <param name="Delivery">納入先。</param>
/// <param name="Lines">明細。</param>
/// <param name="Totals">合計。</param>
/// <param name="CreatedBy">登録したユーザー。</param>
/// <param name="CreatedAt">登録日時。</param>
/// <param name="RowVersion">行バージョン。</param>
public sealed record SalesOrderDetail(
    int Id, string OrderNumber, DateOnly OrderDate, DateOnly? RequestedDeliveryDate,
    string CustomerCode, string CustomerName, string? StaffName, string? DepartmentName, string? Note,
    SalesOrderStatus Status, bool CanModify, string? BillingCustomerName, DeliveryInfo? Delivery,
    IReadOnlyList<SalesOrderLineDetail> Lines, SalesOrderTotals Totals,
    string CreatedBy, DateTime CreatedAt, string RowVersion)
{
    /// <summary>輸出免税の取引か（受注した時点の値）。</summary>
    public bool IsExportTrade { get; init; }

    /// <summary>出荷元の倉庫の名称（指定がなければ null）。</summary>
    public string? WarehouseName { get; init; }
}

/// <summary>受注の合計。消費税は、適用した計算単位と丸め方での金額。</summary>
/// <param name="TaxLines">税率ごとの金額と消費税。</param>
/// <param name="Settings">適用した取引条件。</param>
public sealed record SalesOrderTotals(IReadOnlyList<SalesTaxLine> TaxLines, TradeSettings Settings)
{
    /// <summary>税抜の合計。</summary>
    public decimal AmountExcludingTax => TaxLines.Sum(s => s.AmountExcludingTax);

    /// <summary>消費税の合計。</summary>
    public decimal TaxAmount => TaxLines.Sum(s => s.TaxAmount);

    /// <summary>税込の合計。</summary>
    public decimal AmountIncludingTax => AmountExcludingTax + TaxAmount;
}

