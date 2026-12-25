using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Application.Reports;

/// <summary>伝票の明細を、納品書と請求書の行にする。</summary>
public static class ReportLines
{
    /// <summary>売上伝票の明細を、帳票の行にする。</summary>
    /// <param name="line">伝票の明細。</param>
    /// <param name="productCode">商品コード。</param>
    /// <returns>帳票の行。</returns>
    public static DeliveryNoteLine From(SalesSlipLine line, string productCode)
    {
        ArgumentNullException.ThrowIfNull(line);
        var name = line.ProductName;
        if (line.RelatedSlipNumber is { } related)
        {
            name += $"（元伝票 {related}）";
        }

        // 消費税調整は金額欄が0なので、調整する消費税を内容に書く。
        if (line.TaxDelta != 0)
        {
            name += $"（消費税のみ {line.TaxDelta:+#,##0;-#,##0} 円）";
        }

        return new DeliveryNoteLine(
            line.LineNo, productCode, name, line.Quantity, line.Unit, line.UnitPrice, line.Amount,
            line.TaxCategory == TaxCategory.Reduced)
        {
            IsAdjustment = line.Behavior.IsAdjustment(),
            IsTaxInclusive = line.IsTaxInclusive && !line.Behavior.IsAdjustment(),
        };
    }
}
