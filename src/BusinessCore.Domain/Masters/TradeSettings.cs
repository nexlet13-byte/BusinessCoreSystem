using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Masters;

/// <summary>
/// 取引に適用する税と端数処理の設定。
/// 得意先が「指定なし」（null）の項目は、会社の設定を使う。この解決はここ1か所だけで行う。
/// </summary>
public sealed record TradeSettings(TaxCalculationUnit TaxUnit, RoundingMode TaxRounding, RoundingMode AmountRounding)
{
    public static TradeSettings Default { get; } = new(TaxCalculationUnit.Invoice, RoundingMode.Floor, RoundingMode.Floor);

    public static TradeSettings Resolve(CompanyProfile? company, Customer? customer)
        => new(
            customer?.TaxCalculationUnit ?? company?.TaxCalculationUnit ?? Default.TaxUnit,
            customer?.TaxRounding ?? company?.TaxRounding ?? Default.TaxRounding,
            customer?.AmountRounding ?? company?.AmountRounding ?? Default.AmountRounding);
}
