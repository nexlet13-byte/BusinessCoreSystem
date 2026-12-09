using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Accounting;

/// <summary>仕訳の1行。借方か貸方のどちらかに金額を持つ。赤仕訳はマイナスの金額。</summary>
public class JournalLine
{
    private JournalLine()
    {
    }

    public int Id { get; private set; }

    public int JournalEntryId { get; private set; }

    public int LineNo { get; internal set; }

    public int AccountId { get; private set; }

    public decimal Debit { get; private set; }

    public decimal Credit { get; private set; }

    /// <summary>補助（得意先）。売掛金などの相手先。</summary>
    public int? CustomerId { get; private set; }

    public static JournalLine OfDebit(int accountId, decimal amount, int? customerId = null)
        => new() { AccountId = accountId, Debit = amount, CustomerId = customerId };

    public static JournalLine OfCredit(int accountId, decimal amount, int? customerId = null)
        => new() { AccountId = accountId, Credit = amount, CustomerId = customerId };

    internal JournalLine Negate()
        => new() { LineNo = LineNo, AccountId = AccountId, Debit = -Debit, Credit = -Credit, CustomerId = CustomerId };
}

/// <summary>
/// 仕訳。借方合計と貸方合計は必ず一致する（貸借平均の原理）。
/// 登録した仕訳は変更も削除もせず、訂正は赤仕訳（マイナス）を追加する。
/// </summary>
public class JournalEntry : AuditableEntity
{
    private JournalEntry()
    {
    }

    public string EntryNumber { get; private set; } = string.Empty;

    public DateOnly EntryDate { get; private set; }

    public string Description { get; private set; } = string.Empty;

    public List<JournalLine> Lines { get; private set; } = [];

    public decimal TotalDebit => Lines.Sum(l => l.Debit);

    public decimal TotalCredit => Lines.Sum(l => l.Credit);

    public static JournalEntry Create(string number, DateOnly date, string description, IEnumerable<JournalLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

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

        return new JournalEntry { EntryNumber = number, EntryDate = date, Description = description, Lines = kept };
    }

    /// <summary>この仕訳を打ち消す赤仕訳を作る。</summary>
    public JournalEntry Reverse(string number, DateOnly date, string description)
        => new() { EntryNumber = number, EntryDate = date, Description = description, Lines = Lines.Select(l => l.Negate()).ToList() };
}
