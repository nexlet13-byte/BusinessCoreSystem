using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Accounting;

/// <summary>仕訳の1行。借方か貸方のどちらかに金額を持つ。赤仕訳はマイナスの金額。</summary>
public class JournalLine
{
    /// <summary>EF Core が読み込むためのコンストラクタ。</summary>
    private JournalLine()
    {
    }

    /// <summary>主キー。</summary>
    public int Id { get; private set; }

    /// <summary>仕訳の Id。</summary>
    public int JournalEntryId { get; private set; }

    /// <summary>行番号。</summary>
    public int LineNo { get; internal set; }

    /// <summary>勘定科目の Id。</summary>
    public int AccountId { get; private set; }

    /// <summary>借方の金額。</summary>
    public decimal Debit { get; private set; }

    /// <summary>貸方の金額。</summary>
    public decimal Credit { get; private set; }

    /// <summary>補助（得意先）。売掛金などの相手先。</summary>
    public int? CustomerId { get; private set; }

    /// <summary>補助（仕入先）。買掛金などの相手先。得意先とは同時に持たない。</summary>
    public int? SupplierId { get; private set; }

    /// <summary>借方の行を作る。</summary>
    /// <param name="accountId">勘定科目の Id。</param>
    /// <param name="amount">金額。</param>
    /// <param name="customerId">補助の得意先の Id。</param>
    /// <param name="supplierId">補助の仕入先の Id。得意先とは同時に指定しない。</param>
    /// <returns>作成した仕訳の行。</returns>
    public static JournalLine OfDebit(int accountId, decimal amount, int? customerId = null, int? supplierId = null)
        => new() { AccountId = accountId, Debit = amount, CustomerId = customerId, SupplierId = supplierId };

    /// <summary>貸方の行を作る。</summary>
    /// <param name="accountId">勘定科目の Id。</param>
    /// <param name="amount">金額。</param>
    /// <param name="customerId">補助の得意先の Id。</param>
    /// <param name="supplierId">補助の仕入先の Id。得意先とは同時に指定しない。</param>
    /// <returns>作成した仕訳の行。</returns>
    public static JournalLine OfCredit(int accountId, decimal amount, int? customerId = null, int? supplierId = null)
        => new() { AccountId = accountId, Credit = amount, CustomerId = customerId, SupplierId = supplierId };

    /// <summary>借方と貸方の金額の符号を反転した行を作る。</summary>
    /// <returns>赤仕訳の行。</returns>
    internal JournalLine Negate()
        => new() { LineNo = LineNo, AccountId = AccountId, Debit = -Debit, Credit = -Credit, CustomerId = CustomerId, SupplierId = SupplierId };
}

/// <summary>
/// 仕訳。借方合計と貸方合計は必ず一致する（貸借平均の原理）。
/// 登録した仕訳は変更も削除もせず、訂正は赤仕訳（マイナス）を追加する。
/// </summary>
public class JournalEntry : AuditableEntity
{
    /// <summary>EF Core が読み込むためのコンストラクタ。</summary>
    private JournalEntry()
    {
    }

    /// <summary>仕訳の種別（何の業務から作った仕訳か）。</summary>
    public JournalSourceType SourceType { get; private set; }

    /// <summary>仕訳番号。</summary>
    public string EntryNumber { get; private set; } = string.Empty;

    /// <summary>仕訳の日付。</summary>
    public DateOnly EntryDate { get; private set; }

    /// <summary>摘要。</summary>
    public string Description { get; private set; } = string.Empty;

    /// <summary>仕訳の行。</summary>
    public List<JournalLine> Lines { get; private set; } = [];

    /// <summary>借方の合計。</summary>
    public decimal TotalDebit => Lines.Sum(l => l.Debit);

    /// <summary>貸方の合計。</summary>
    public decimal TotalCredit => Lines.Sum(l => l.Credit);

    /// <summary>仕訳を作る。金額が0の行は除き、貸借が一致することを確かめる。</summary>
    /// <param name="sourceType">仕訳の種別。</param>
    /// <param name="number">仕訳番号。</param>
    /// <param name="date">仕訳の日付。</param>
    /// <param name="description">摘要。</param>
    /// <param name="lines">仕訳の行。</param>
    /// <returns>作成した仕訳。</returns>
    public static JournalEntry Create(
        JournalSourceType sourceType, string number, DateOnly date, string description, IEnumerable<JournalLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (!Enum.IsDefined(sourceType))
        {
            throw new DomainException("仕訳の種別が正しくありません。");
        }

        // 金額が0の行（消費税0円など）は作らない。
        var kept = lines.Where(l => l.Debit != 0 || l.Credit != 0).ToList();
        if (kept.Count < 2)
        {
            throw new DomainException("仕訳には借方と貸方の行が必要です。");
        }

        // 借方だけ、貸方だけの行（片側の行どうしを打ち消して合計を合わせたもの）は、仕訳にならない。
        if (kept.All(l => l.Debit == 0) || kept.All(l => l.Credit == 0))
        {
            throw new DomainException("仕訳には借方と貸方の行が必要です。");
        }

        if (kept.Sum(l => l.Debit) != kept.Sum(l => l.Credit))
        {
            throw new DomainException("仕訳の借方合計と貸方合計が一致しません。");
        }

        for (var i = 0; i < kept.Count; i++)
        {
            kept[i].LineNo = i + 1;
        }

        return new JournalEntry { SourceType = sourceType, EntryNumber = number, EntryDate = date, Description = description, Lines = kept };
    }

    /// <summary>この仕訳を打ち消す赤仕訳を作る。種別は元の仕訳と同じ。</summary>
    /// <param name="number">赤仕訳の番号。</param>
    /// <param name="date">赤仕訳の日付。</param>
    /// <param name="description">摘要。</param>
    /// <returns>作成した赤仕訳。</returns>
    public JournalEntry Reverse(string number, DateOnly date, string description)
        => new() { SourceType = SourceType, EntryNumber = number, EntryDate = date, Description = description, Lines = Lines.Select(l => l.Negate()).ToList() };
}
