namespace BusinessCore.Domain.Billing;

/// <summary>貸倒引当金の率（年齢表の区分ごと）。単位は%で、0.30 は 0.3% を表す。</summary>
/// <param name="Current">当月に発生した売掛金の率。</param>
/// <param name="OneMonth">1か月前に発生した売掛金の率。</param>
/// <param name="TwoMonths">2か月前に発生した売掛金の率。</param>
/// <param name="ThreeMonthsOrMore">3か月以上前に発生した売掛金の率。</param>
public sealed record AllowanceRates(decimal Current, decimal OneMonth, decimal TwoMonths, decimal ThreeMonthsOrMore)
{
    /// <summary>率が 0〜100% で、小数2桁までであることを確認する。</summary>
    /// <exception cref="Common.DomainException">範囲や桁数が正しくないとき。</exception>
    public void Validate()
    {
        foreach (var rate in new[] { Current, OneMonth, TwoMonths, ThreeMonthsOrMore })
        {
            if (rate is < 0 or > 100)
            {
                throw new Common.DomainException("率は 0 から 100 の間で入力してください。");
            }

            if (rate != decimal.Round(rate, 2))
            {
                throw new Common.DomainException("率は小数第2位までで入力してください。");
            }
        }
    }
}

/// <summary>貸倒引当金の必要額の計算。</summary>
public static class AllowanceCalculator
{
    /// <summary>
    /// 引当の対象になる売掛金を、区分ごとに合計する。
    /// 前受や過入金のマイナスの残高は、貸倒れの心配がないので対象にしない。
    /// </summary>
    /// <param name="perCustomer">請求先ごとの、発生月で分けた売掛金。</param>
    /// <returns>区分ごとの対象額。</returns>
    public static AgingBuckets Targets(IEnumerable<AgingBuckets> perCustomer)
    {
        ArgumentNullException.ThrowIfNull(perCustomer);
        return AgingBuckets.Sum(perCustomer.Select(a => new AgingBuckets(
            Math.Max(a.Current, 0), Math.Max(a.OneMonth, 0), Math.Max(a.TwoMonths, 0), Math.Max(a.ThreeMonthsOrMore, 0))));
    }

    /// <summary>区分ごとの対象額に率を掛けて、必要額を求める。円未満は四捨五入する。</summary>
    /// <param name="targets">区分ごとの対象額。</param>
    /// <param name="rates">区分ごとの率（%）。</param>
    /// <returns>区分ごとの必要額。</returns>
    public static AgingBuckets Required(AgingBuckets targets, AllowanceRates rates)
    {
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(rates);
        rates.Validate();
        static decimal Amount(decimal target, decimal rate) => decimal.Round(target * rate / 100, 0, MidpointRounding.AwayFromZero);
        return new AgingBuckets(
            Amount(targets.Current, rates.Current), Amount(targets.OneMonth, rates.OneMonth),
            Amount(targets.TwoMonths, rates.TwoMonths), Amount(targets.ThreeMonthsOrMore, rates.ThreeMonthsOrMore));
    }
}
