using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Masters;

/// <summary>
/// 取引に適用する税と端数処理の設定。
/// 得意先が「指定なし」（null）の項目は、会社の設定を使う。この解決はここ1か所だけで行う。
/// </summary>
/// <param name="TaxUnit">消費税の端数処理をする単位。</param>
/// <param name="TaxRounding">消費税の端数処理方法。</param>
/// <param name="AmountRounding">明細金額の端数処理方法。</param>
public sealed record TradeSettings(TaxCalculationUnit TaxUnit, RoundingMode TaxRounding, RoundingMode AmountRounding)
{
    /// <summary>得意先にも会社にも指定がないときの既定の設定。</summary>
    public static TradeSettings Default { get; } = new(TaxCalculationUnit.Invoice, RoundingMode.Floor, RoundingMode.Floor);

    /// <summary>
    /// 得意先の指定、会社の設定、既定値の順で、適用する設定を決める。
    /// 現金の得意先は請求書を作らず、納品書を適格請求書として渡すので、消費税の端数処理の単位は、指定にかかわらず伝票にする。
    /// </summary>
    /// <param name="company">自社情報（未登録なら null）。</param>
    /// <param name="customer">得意先（指定がない場合は null）。</param>
    /// <returns>適用する取引条件。</returns>
    public static TradeSettings Resolve(CompanyProfile? company, Customer? customer)
        => new(
            customer?.SettlementType == SettlementType.Cash
                ? TaxCalculationUnit.Slip
                : customer?.TaxCalculationUnit ?? company?.TaxCalculationUnit ?? Default.TaxUnit,
            customer?.TaxRounding ?? company?.TaxRounding ?? Default.TaxRounding,
            customer?.AmountRounding ?? company?.AmountRounding ?? Default.AmountRounding);
}
