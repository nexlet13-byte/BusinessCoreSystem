using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Masters;

/// <summary>
/// 銀行（支店）マスタ。全国銀行協会のデータと同じく、1支店を1行にする（銀行コードと支店コードの組で一意）。
/// </summary>
public class BankBranch : AuditableEntity, IActivatable
{
    /// <summary>銀行コードの桁数。</summary>
    public const int BankCodeLength = 4;

    /// <summary>支店コードの桁数。</summary>
    public const int BranchCodeLength = 3;

    /// <summary>銀行名・支店名の最大文字数。</summary>
    public const int NameMaxLength = 50;

    /// <summary>銀行コード（4桁の数字）。</summary>
    public string BankCode { get; set; } = string.Empty;

    /// <summary>銀行名。</summary>
    public string BankName { get; set; } = string.Empty;

    /// <summary>支店コード（3桁の数字）。</summary>
    public string BranchCode { get; set; } = string.Empty;

    /// <summary>支店名。</summary>
    public string BranchName { get; set; } = string.Empty;

    /// <summary>有効かどうか。無効にした支店は、新しい口座では選べない。</summary>
    public bool IsActive { get; set; } = true;
}
