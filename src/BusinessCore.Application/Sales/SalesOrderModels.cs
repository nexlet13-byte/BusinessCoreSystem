using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Application.Sales;

/// <summary>受注一覧の検索条件。受注番号は部分一致、得意先コードは完全一致。</summary>
public sealed record SalesOrderSearch(
    string? OrderNumber = null, string? CustomerCode = null, SalesOrderStatus? Status = null,
    DateOnly? From = null, DateOnly? To = null, int Page = 1, string? DeliveryName = null);

public sealed record SalesOrderListItem(
    int Id, string OrderNumber, DateOnly OrderDate, DateOnly? RequestedDeliveryDate,
    string CustomerName, decimal AmountExcludingTax, SalesOrderStatus Status, string? DeliveryName);

public sealed record SalesOrderLineDetail(
    int LineNo, string ProductCode, string ProductName, string Unit, decimal Quantity, decimal UnitPrice,
    TaxCategory TaxCategory, decimal Amount, decimal ShippedQuantity, decimal RemainingQuantity,
    string CategoryName, decimal LostQuantity, string BaseUnit, decimal ConversionQuantity);

public sealed record SalesOrderDetail(
    int Id, string OrderNumber, DateOnly OrderDate, DateOnly? RequestedDeliveryDate,
    string CustomerCode, string CustomerName, string? StaffName, string? DepartmentName, string? Note,
    SalesOrderStatus Status, bool CanModify, string? BillingCustomerName, DeliveryInfo? Delivery,
    IReadOnlyList<SalesOrderLineDetail> Lines, SalesOrderTotals Totals,
    string CreatedBy, DateTime CreatedAt, string RowVersion);

/// <summary>受注の合計。消費税は、適用した計算単位と丸め方での金額。</summary>
public sealed record SalesOrderTotals(IReadOnlyList<SalesTaxLine> TaxLines, TradeSettings Settings)
{
    public decimal AmountExcludingTax => TaxLines.Sum(s => s.AmountExcludingTax);

    public decimal TaxAmount => TaxLines.Sum(s => s.TaxAmount);

    public decimal AmountIncludingTax => AmountExcludingTax + TaxAmount;
}

