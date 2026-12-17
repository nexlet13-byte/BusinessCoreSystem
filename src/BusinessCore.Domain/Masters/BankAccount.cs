using System.ComponentModel.DataAnnotations;
using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Masters;

/// <summary>預金の種別。仕訳では、普通預金と当座預金の科目に使い分ける。</summary>
public enum DepositType
{
    /// <summary>普通預金。</summary>
    [Display(Name = "普通")]
    Ordinary = 1,

    /// <summary>当座預金。</summary>
    [Display(Name = "当座")]
    Current = 2,
}

/// <summary>自社の銀行口座マスタ。入金（振込・手形の決済）で入金先の口座に選び、支払では支払元の口座に使う。</summary>
public class BankAccount : AuditableEntity, IActivatable
{
    /// <summary>口座コードの最大文字数。</summary>
    public const int CodeMaxLength = 10;

    /// <summary>口座番号の最大桁数。</summary>
    public const int AccountNumberMaxLength = 7;

    /// <summary>口座名義の最大文字数。</summary>
    public const int HolderNameMaxLength = 50;

    /// <summary>口座コード（社内での呼び名。一意）。</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>銀行（支店）の Id。</summary>
    public int BankBranchId { get; set; }

    /// <summary>預金の種別。</summary>
    public DepositType DepositType { get; set; } = DepositType.Ordinary;

    /// <summary>口座番号（数字、7桁まで）。</summary>
    public string AccountNumber { get; set; } = string.Empty;

    /// <summary>口座名義。</summary>
    public string HolderName { get; set; } = string.Empty;

    /// <summary>有効かどうか。無効にした口座は、新しい入金では選べない。</summary>
    public bool IsActive { get; set; } = true;
}
