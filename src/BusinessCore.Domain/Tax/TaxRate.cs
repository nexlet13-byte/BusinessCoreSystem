using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Tax;

/// <summary>税区分と税率の組み合わせ。</summary>
/// <param name="Category">税区分。</param>
/// <param name="Rate">税率（0.10 は10%）。</param>
public sealed record TaxRate(TaxCategory Category, decimal Rate)
{
    /// <summary>帳票表示用のラベル（例：「10%」「8%（軽減）」）。</summary>
    public string Label => Category switch
    {
        TaxCategory.Reduced => $"{Rate * 100:0}%（軽減）",
        TaxCategory.ExportExempt => "免税",
        TaxCategory.OutOfScope => "対象外",
        TaxCategory.Exempt => "非課税",
        _ => $"{Rate * 100:0}%",
    };

    /// <summary>税率ごとの内訳の見出し（課税の区分は「10% 対象」、消費税額を計算しない区分は「免税 金額」）。</summary>
    public string AmountLabel => Category.IsTaxable() ? $"{Label} 対象" : $"{Label} 金額";
}

/// <summary>税率表の1期間分。</summary>
/// <param name="From">適用開始日。</param>
/// <param name="Standard">標準税率。</param>
/// <param name="Reduced">軽減税率（適用前は null）。</param>
public sealed record TaxRateEntry(DateOnly From, decimal Standard, decimal? Reduced);

/// <summary>
/// 税率表。税率は法令で決まる値なので、マスタではなく履歴つきでコードに持つ。
/// 2019年10月1日から 標準10%・軽減8%。
/// </summary>
public static class TaxRateTable
{
    private static readonly (DateOnly From, decimal Standard, decimal? Reduced)[] History =
    [
        (new DateOnly(1997, 4, 1), 0.05m, null),
        (new DateOnly(2014, 4, 1), 0.08m, null),
        (new DateOnly(2019, 10, 1), 0.10m, 0.08m),
    ];

    /// <summary>税率表の全期間（適用開始日の順）。画面が、受注日の税率を引くために読む。</summary>
    public static IReadOnlyList<TaxRateEntry> Entries { get; } = History.Select(h => new TaxRateEntry(h.From, h.Standard, h.Reduced)).ToList();

    /// <summary>指定した日に適用される税率を返す。</summary>
    /// <param name="category">税区分。</param>
    /// <param name="date">取引日。</param>
    /// <returns>税区分と税率の組み合わせ。</returns>
    public static TaxRate Get(TaxCategory category, DateOnly date)
    {
        if (!category.IsTaxable())
        {
            // 輸出免税・不課税・非課税は、日付に関係なく、消費税額を計算しない。
            return Enum.IsDefined(category)
                ? new TaxRate(category, 0m)
                : throw new ArgumentOutOfRangeException(nameof(category), category, null);
        }

        var entry = History.LastOrDefault(h => h.From <= date);
        if (entry == default)
        {
            throw new DomainException($"{date:yyyy/MM/dd} に対応する税率がありません。");
        }

        return category switch
        {
            TaxCategory.Standard => new TaxRate(category, entry.Standard),
            TaxCategory.Reduced => new TaxRate(category, entry.Reduced
                ?? throw new DomainException($"{date:yyyy/MM/dd} は軽減税率の適用前の日付です。")),
            _ => throw new ArgumentOutOfRangeException(nameof(category), category, null),
        };
    }
}
