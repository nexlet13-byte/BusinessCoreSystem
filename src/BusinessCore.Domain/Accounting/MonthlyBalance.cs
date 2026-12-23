namespace BusinessCore.Domain.Accounting;

/// <summary>
/// 月次残高。仕訳明細を「月 × 勘定科目 × 補助（得意先・仕入先）」で集計した、借方計・貸方計。
/// 仕訳が正で、これは読み取りを速くするための集計。仕訳を保存するときに同じトランザクションで更新する。
/// </summary>
public class MonthlyBalance
{
    /// <summary>補助の得意先がない行の <see cref="CustomerId"/>。</summary>
    public const int NoCustomer = 0;

    /// <summary>補助の仕入先がない行の <see cref="SupplierId"/>。</summary>
    public const int NoSupplier = 0;

    /// <summary>主キー。</summary>
    public int Id { get; private set; }

    /// <summary>月初の日付（毎月1日）。</summary>
    public DateOnly MonthStart { get; private set; }

    /// <summary>勘定科目の Id。</summary>
    public int AccountId { get; private set; }

    /// <summary>補助の得意先の Id。補助がないときは <see cref="NoCustomer"/>（0）。</summary>
    public int CustomerId { get; private set; }

    /// <summary>補助の仕入先の Id。補助がないときは <see cref="NoSupplier"/>（0）。得意先と同時には持たない。</summary>
    public int SupplierId { get; private set; }

    /// <summary>その月の借方の合計（赤仕訳のマイナスを含む）。</summary>
    public decimal Debit { get; private set; }

    /// <summary>その月の貸方の合計（赤仕訳のマイナスを含む）。</summary>
    public decimal Credit { get; private set; }
}
