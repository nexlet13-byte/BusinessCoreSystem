using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Application.Sales;

public sealed record SalesOrderSearch(
    string? Keyword = null, SalesOrderStatus? Status = null, DateOnly? From = null, DateOnly? To = null, int Page = 1);

public sealed record SalesOrderListItem(
    int Id, string OrderNumber, DateOnly OrderDate, DateOnly? RequestedDeliveryDate,
    string CustomerName, decimal AmountExcludingTax, SalesOrderStatus Status);

public sealed record SalesOrderLineDetail(
    int LineNo, string ProductCode, string ProductName, string Unit, decimal Quantity, decimal UnitPrice,
    TaxCategory TaxCategory, decimal Amount, decimal ShippedQuantity, decimal RemainingQuantity);

public sealed record SalesOrderDetail(
    int Id, string OrderNumber, DateOnly OrderDate, DateOnly? RequestedDeliveryDate,
    string CustomerCode, string CustomerName, string? StaffName, string? Note, SalesOrderStatus Status, bool CanModify,
    IReadOnlyList<SalesOrderLineDetail> Lines, SalesOrderTotals Totals,
    string CreatedBy, DateTime CreatedAt, string RowVersion);

/// <summary>受注の合計。消費税は、適用した計算単位と丸め方での金額。</summary>
public sealed record SalesOrderTotals(IReadOnlyList<SalesTaxLine> TaxLines, TradeSettings Settings)
{
    public decimal AmountExcludingTax => TaxLines.Sum(s => s.AmountExcludingTax);

    public decimal TaxAmount => TaxLines.Sum(s => s.TaxAmount);

    public decimal AmountIncludingTax => AmountExcludingTax + TaxAmount;
}

public sealed record CustomerOption(int Id, string Code, string Name);

public sealed record ProductOption(int Id, string Code, string Name);

public sealed record ProductLookup(int Id, string Unit, decimal UnitPrice, string TaxLabel);
