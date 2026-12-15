namespace BusinessCore.Domain.Billing;

/// <summary>売掛金を発生した月で分けた金額（年齢表の1行分、または合計）。</summary>
/// <param name="Current">当月に発生した分。残高がマイナス（前受・過入金）のときは、その金額。</param>
/// <param name="OneMonth">1か月前に発生した分。</param>
/// <param name="TwoMonths">2か月前に発生した分。</param>
/// <param name="ThreeMonthsOrMore">3か月以上前に発生した分。</param>
public sealed record AgingBuckets(
    decimal Current = 0, decimal OneMonth = 0, decimal TwoMonths = 0, decimal ThreeMonthsOrMore = 0)
{
    /// <summary>合計（売掛金の残高）。</summary>
    public decimal Total => Current + OneMonth + TwoMonths + ThreeMonthsOrMore;

    /// <summary>どの区分も0か。</summary>
    public bool IsEmpty => this == new AgingBuckets();

    /// <summary>区分ごとに合計する。</summary>
    /// <param name="amounts">合計する金額。</param>
    /// <returns>合計。</returns>
    public static AgingBuckets Sum(IEnumerable<AgingBuckets> amounts)
    {
        ArgumentNullException.ThrowIfNull(amounts);
        return amounts.Aggregate(new AgingBuckets(), (total, a) => new AgingBuckets(
            total.Current + a.Current, total.OneMonth + a.OneMonth, total.TwoMonths + a.TwoMonths,
            total.ThreeMonthsOrMore + a.ThreeMonthsOrMore));
    }
}

/// <summary>
/// 売掛金の年齢表の計算。入金は古い売掛金から充当されるとみなし（先入先出）、
/// 残っている残高が、どの月に発生した売上なのかを求める。
/// </summary>
public static class ReceivableAging
{
    /// <summary>区分の数（当月、1か月前、2か月前、3か月以上前）。</summary>
    public const int BucketCount = 4;

    /// <summary>発生した月が、対象の月の何か月前かを返す。</summary>
    /// <param name="target">対象の月（年と月だけを使う）。</param>
    /// <param name="year">発生した年。</param>
    /// <param name="month">発生した月。</param>
    /// <returns>何か月前か（当月は0）。</returns>
    public static int MonthsBefore(DateOnly target, int year, int month)
        => ((target.Year - year) * 12) + target.Month - month;

    /// <summary>
    /// 残高を、新しい月の発生分から順に割り当てる。
    /// 入金や返品（貸方・マイナスの借方）は古い分から充当されるので、残るのは新しい月の借方（売上や開始残高）になる。
    /// 月の借方がマイナスになる月（返品など）は、その分を貸方に加えて、古い分から充当する。
    /// 残高が0以下（前受・過入金）のときは、当月の列にそのまま入れる。
    /// </summary>
    /// <param name="credits">貸方の合計（入金など）。</param>
    /// <param name="netDebitsByMonthsBefore">月ごとの借方の差引き。キーは対象の月の何か月前か（0以上）。同じ月の取消はここで打ち消し合っている。</param>
    /// <returns>発生月で分けた金額。</returns>
    public static AgingBuckets Allocate(decimal credits, IReadOnlyDictionary<int, decimal> netDebitsByMonthsBefore)
    {
        ArgumentNullException.ThrowIfNull(netDebitsByMonthsBefore);
        var debits = netDebitsByMonthsBefore.ToDictionary(d => d.Key, d => Math.Max(d.Value, 0));
        var totalCredits = credits + netDebitsByMonthsBefore.Values.Where(v => v < 0).Sum(v => -v);
        var balance = debits.Values.Sum() - totalCredits;
        if (balance <= 0)
        {
            return new AgingBuckets(Current: balance);
        }

        var buckets = new decimal[BucketCount];
        var remaining = balance;
        for (var bucket = 0; bucket < BucketCount && remaining > 0; bucket++)
        {
            // 最後の区分は、3か月以上前をまとめる。
            var debit = bucket < BucketCount - 1
                ? debits.GetValueOrDefault(bucket)
                : debits.Where(d => d.Key >= bucket).Sum(d => d.Value);
            buckets[bucket] = Math.Min(remaining, debit);
            remaining -= buckets[bucket];
        }

        // 借方の合計は残高以上なので通常は残らない。残ったら、最も古い区分に入れて合計を保つ。
        buckets[BucketCount - 1] += remaining;
        return new AgingBuckets(buckets[0], buckets[1], buckets[2], buckets[3]);
    }
}
