using System.ComponentModel.DataAnnotations;

namespace BusinessCore.Domain.Masters;

/// <summary>得意先との代金の決済の仕方。</summary>
public enum SettlementType
{
    /// <summary>掛け。請求書で請求し、あとで入金を受ける。</summary>
    [Display(Name = "掛け（請求書で請求）")]
    Credit = 1,

    /// <summary>現金。売上と同時に現金を受け取る。請求書は作らない。</summary>
    [Display(Name = "現金（売上と同時に入金）")]
    Cash = 2,
}
