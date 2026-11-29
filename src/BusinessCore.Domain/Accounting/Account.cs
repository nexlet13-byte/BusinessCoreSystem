using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Accounting;

/// <summary>勘定科目マスタ。</summary>
public class Account : AuditableEntity
{
    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public AccountCategory Category { get; set; }

    /// <summary>評価勘定（貸倒引当金など。区分とは逆の側が通常の残高になる）。</summary>
    public bool IsContra { get; set; }

    /// <summary>仕訳の自動生成で使う科目。削除や区分の変更を禁止する。</summary>
    public bool IsSystem { get; set; }

    public int DisplayOrder { get; set; }

    /// <summary>通常の残高が借方か。</summary>
    public bool IsDebitNormal => Category.IsDebitNormal() ^ IsContra;
}
