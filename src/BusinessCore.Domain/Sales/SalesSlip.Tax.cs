using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Sales;

/// <summary>出荷・売上伝票の消費税の計算と反映。</summary>
public partial class SalesSlip
{
    /// <summary>指定した日の税率で、この伝票の消費税を計算する。</summary>
    /// <param name="date">税率を決める日付。</param>
    /// <param name="enteredTax">手入力した消費税額。</param>
    /// <returns>税率ごとの金額と消費税。</returns>
    public IReadOnlyList<SalesTaxLine> CalculateTax(DateOnly date, IReadOnlyDictionary<TaxCategory, decimal>? enteredTax)
        => SalesTax.Calculate(
            Lines.Select(l => new TaxableLine(l.Amount, TaxRateTable.Get(l.TaxCategory, date))), Settings, enteredTax,
            Lines.GroupBy(l => l.TaxCategory).ToDictionary(g => g.Key, g => g.Sum(l => l.TaxDelta)));

    /// <summary>手入力した消費税（消費税調整の額を除く）。</summary>
    /// <returns>税区分ごとの手入力した消費税額。</returns>
    private Dictionary<TaxCategory, decimal> EnteredTaxes()
        => Taxes.Where(t => t.IsAdjusted).ToDictionary(t => t.TaxCategory, t => t.TaxAmount - t.AdjustmentAmount);

    /// <summary>税額の計算結果を、伝票の税率ごとの行と合計に反映する。</summary>
    /// <param name="taxes">税率ごとの計算結果。</param>
    private void ApplyTax(IReadOnlyList<SalesTaxLine> taxes)
    {
        foreach (var tax in taxes)
        {
            var row = Taxes.SingleOrDefault(t => t.TaxCategory == tax.TaxRate.Category);
            if (row is null)
            {
                row = new SalesSlipTax { TaxCategory = tax.TaxRate.Category };
                Taxes.Add(row);
            }

            row.TaxRate = tax.TaxRate.Rate;
            row.AmountExcludingTax = tax.AmountExcludingTax;
            row.TaxAmount = tax.TaxAmount;
            row.IsAdjusted = tax.EnteredTax is not null && tax.Error is null;
            row.AdjustmentAmount = tax.AdditionalTax;
        }

        AmountExcludingTax = Taxes.Sum(t => t.AmountExcludingTax);
        TaxAmount = Taxes.Sum(t => t.TaxAmount);
    }
}
