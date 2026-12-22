using BusinessCore.Application.Reports;

namespace BusinessCore.Infrastructure.Reports;

/// <summary>入金集計の PDF（A4縦）。表の作りは、売上集計・入金集計で共通（<see cref="SummaryPdfRenderer"/>）。</summary>
public sealed class ReceiptSummaryRenderer : IReceiptSummaryRenderer
{
    /// <inheritdoc/>
    public byte[] Render(ReceiptSummaryModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return SummaryPdfRenderer.Render(model.ToTable());
    }
}
